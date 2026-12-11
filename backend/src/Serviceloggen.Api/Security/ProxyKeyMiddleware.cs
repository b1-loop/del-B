using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace Serviceloggen.Api.Security;

// En länk i kedjan (middleware) som ser till att API:t bara tar emot anrop som kommer genom appens webbserver (nginx).
// Bakgrunden är säkerhetsgenomgången (docs/sakerhet): hos Render ligger API:t på en egen publik adress,
// så vem som helst kunde anropa det direkt och gå förbi nginx.
// Lösningen är en delad nyckel. nginx skickar den i rubriken X-Proxy-Key, och den som saknar rätt nyckel får 403.
// Nyckeln ersätter inte inloggningen. Den kommer före: först "kommer anropet från appen?", sedan "vem är användaren?".
// Klassen ligger i Api, eftersom den handlar om hur HTTP-anrop når fram och inte om någon regel i verksamheten.
public class ProxyKeyMiddleware
{
    // Rubriken som nginx lägger nyckeln i. Se frontend/nginx/default.conf.template.
    public const string HeaderName = "X-Proxy-Key";

    // Hälsokontrollen är undantagen. Render anropar den direkt, utan nyckel, för att veta om tjänsten lever,
    // och den lämnar inte ut något annat än {"status":"ok"}.
    private const string HealthPath = "/api/health";

    private readonly RequestDelegate _next;

    // Nyckeln som bytes, eller null om ingen nyckel är inställd. Då är kontrollen avstängd.
    private readonly byte[]? _expectedKey;

    // Skapas en gång när appen startar. "next" är nästa länk i kedjan.
    // Nyckeln läses från inställningen Proxy:Key (miljövariabeln Proxy__Key i drift) och står aldrig i koden.
    public ProxyKeyMiddleware(RequestDelegate next, IConfiguration configuration, ILogger<ProxyKeyMiddleware> logger)
    {
        _next = next;

        var key = configuration["Proxy:Key"];

        if (string.IsNullOrWhiteSpace(key))
        {
            // Utan nyckel släpps alla anrop igenom, som förut. Det behövs lokalt och i testerna, där ingen nginx står framför.
            // Varningen gör att det syns i loggen om nyckeln skulle saknas i drift.
            logger.LogWarning("Inställningen 'Proxy:Key' saknas. API:t tar emot anrop från alla, inte bara från appens webbserver.");
        }
        else
        {
            _expectedKey = Encoding.UTF8.GetBytes(key);
        }
    }

    // Körs för varje anrop. IProblemDetailsService skickas in av ASP.NET och skriver felsvar i formatet ProblemDetails.
    public async Task InvokeAsync(HttpContext context, IProblemDetailsService problemDetails)
    {
        var isHealthCheck = context.Request.Path.Equals(HealthPath, StringComparison.OrdinalIgnoreCase);

        if (_expectedKey is null || isHealthCheck || HasValidKey(context.Request))
        {
            // Släpper anropet vidare till nästa länk: inloggning, behörighet och till sist controllern.
            await _next(context);
            return;
        }

        // Anropet kom inte genom appen. Det stoppas här och når aldrig inloggningen eller någon controller.
        context.Response.StatusCode = StatusCodes.Status403Forbidden;

        await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Åtkomst nekad",
                Detail = "API:t tar bara emot anrop som kommer genom appen."
            }
        });
    }

    // Avgör om anropet bär rätt nyckel.
    private bool HasValidKey(HttpRequest request)
    {
        // Rubriken ska finnas exakt en gång. Saknas den, eller skickas flera, är svaret nej.
        if (!request.Headers.TryGetValue(HeaderName, out var values) || values.Count != 1)
        {
            return false;
        }

        var providedKey = Encoding.UTF8.GetBytes(values[0] ?? "");

        // FixedTimeEquals tar lika lång tid oavsett var nycklarna skiljer sig. En vanlig jämförelse (==) slutar
        // vid första tecknet som är fel, och den som mäter svarstiden noga kan då gissa nyckeln ett tecken i taget.
        return CryptographicOperations.FixedTimeEquals(providedKey, _expectedKey);
    }
}
