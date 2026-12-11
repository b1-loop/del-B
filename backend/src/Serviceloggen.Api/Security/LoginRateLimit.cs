using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Serviceloggen.Api.Security;

// Ett tak för hur många inloggningsförsök en och samma avsändare får göra per minut.
// Bakgrunden är säkerhetsgenomgången (docs/sakerhet): kontospärren (MB-6) skyddar varje konto för sig,
// men ingenting hindrade en avsändare från att pröva lösenord mot många konton, eller från att låsa kollegors konton i snabb takt.
// Taket använder ASP.NET:s inbyggda begränsare. Den fungerar som en dörrvakt med en räknare per avsändare.
// Klassen ligger i Api, eftersom den handlar om HTTP-anrop och avsändaradresser, inte om någon regel i verksamheten.
public static class LoginRateLimit
{
    // Namnet på regeln. AuthController pekar ut den med [EnableRateLimiting(LoginRateLimit.PolicyName)].
    public const string PolicyName = "login";

    // Rubriken där frontendens nginx skickar besökarens adress. Se frontend/nginx/default.conf.template.
    public const string ClientAddressHeader = "X-Client-Address";

    // Används om inställningen LoginRateLimit:AttemptsPerMinute saknas.
    private const int DefaultAttemptsPerMinute = 20;

    // Ställer in begränsaren. Anropas en gång från Program.cs när appen startar.
    public static void Configure(RateLimiterOptions options, IConfiguration configuration)
    {
        var attemptsPerMinute = configuration.GetValue("LoginRateLimit:AttemptsPerMinute", DefaultAttemptsPerMinute);

        // 429 betyder "för många anrop". Standardvärdet hade varit 503, som betyder att tjänsten är nere.
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

        // Regeln för inloggningen: varje avsändare får sitt eget fack (partition) med en egen räknare.
        // "Fixed window" betyder att räknaren nollställs en gång i minuten.
        // QueueLimit = 0 gör att försök över taket nekas direkt i stället för att ställas i kö.
        options.AddPolicy(PolicyName, httpContext => RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: SenderOf(httpContext),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = attemptsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

        // Svaret när taket är nått: samma format (ProblemDetails) och språk som de andra felsvaren.
        options.OnRejected = async (context, cancellationToken) =>
        {
            // Retry-After talar om hur länge avsändaren bör vänta, i sekunder. Värdet kommer från begränsaren.
            // I våra prov var det alltid 60, alltså hela fönstret, även när en del av minuten redan hade gått.
            if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            {
                context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
            }

            // Samma svar används för båda taken, men rubriken ska stämma med det som nekades.
            // Vilken regel som gällde står på den endpoint som anropet var på väg till.
            var policy = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
            var title = policy == PolicyName ? "För många inloggningsförsök" : "För många anrop";

            var problemDetails = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();

            await problemDetails.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = context.HttpContext,
                ProblemDetails = new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = title,
                    Detail = "Vänta en minut och försök igen."
                }
            });
        };
    }

    // Avgör vem avsändaren är, alltså vilket fack försöket ska räknas i.
    // Metoden är "internal", alltså synlig i hela Api-projektet, eftersom taket för den publika sidan räknar avsändare på samma sätt.
    internal static string SenderOf(HttpContext httpContext)
    {
        var configuration = httpContext.RequestServices.GetRequiredService<IConfiguration>();
        var proxyKeyIsRequired = !string.IsNullOrWhiteSpace(configuration["Proxy:Key"]);

        if (proxyKeyIsRequired)
        {
            // Hit kommer bara anrop som bar rätt nyckel (se ProxyKeyMiddleware), alltså anrop från vår egen nginx.
            // Därför går det att lita på adressen som nginx har skrivit i rubriken.
            // Utan nyckelkravet hade vem som helst kunnat skriva en ny påhittad adress i varje försök och aldrig nå taket.
            var address = httpContext.Request.Headers[ClientAddressHeader].ToString();

            // En riktig adress är högst 45 tecken. Saknas rubriken eller ser den konstig ut räknas försöket
            // i ett gemensamt fack. Då blir taket trängre, aldrig vidare.
            return address.Length is > 0 and <= 45 ? address : "okänd";
        }

        // Utan nyckel (lokalt och i tester) står ingen nginx framför. Då används adressen som anslutningen kom ifrån.
        return httpContext.Connection.RemoteIpAddress?.ToString() ?? "okänd";
    }
}
