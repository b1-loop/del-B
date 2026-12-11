using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Serviceloggen.Api.Security;

namespace Serviceloggen.IntegrationTests;

// Testar taket för inloggningsförsök per avsändare.
// Bakgrunden är säkerhetsgenomgången (docs/sakerhet): kontospärren (MB-6) skyddar ett konto i taget,
// men ingenting hindrade en avsändare från att pröva lösenord mot många konton.
//
// Testerna startar en egen kopia av API:t med nyckeln påslagen och taket sänkt till tre försök per minut,
// så att de går fort. Varje test får en ny kopia och därmed nollställda räknare.
// De felaktiga försöken görs mot ett anställningsnummer som inte finns, så att inget riktigt testkonto blir låst.
[Collection(ApiCollection.Name)]
public class LoginRateLimitTests : IDisposable
{
    private const string Key = "en-pahittad-nyckel-bara-for-tester";
    private const int Limit = 3;

    private readonly WebApplicationFactory<Program> _api;

    public LoginRateLimitTests(ApiFactory factory)
    {
        _api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Proxy:Key", Key)
            .UseSetting("LoginRateLimit:AttemptsPerMinute", Limit.ToString()));
    }

    public void Dispose() => _api.Dispose();

    // Hjälpmetod: en klient som ser ut som vår nginx. Den skickar nyckeln och besökarens adress.
    // Adresserna är ur 203.0.113.x, en serie som är reserverad för exempel och inte tillhör någon.
    private HttpClient ClientFrom(string address)
    {
        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Add(ProxyKeyMiddleware.HeaderName, Key);
        client.DefaultRequestHeaders.Add(LoginRateLimit.ClientAddressHeader, address);
        return client;
    }

    private static object WrongLogin => new { employeeNumber = "7999", password = "fel-losenord" };
    private static object RightLogin => new { employeeNumber = "1001", password = ApiFactory.TestPassword };

    // Hjälpmetod: gör så många felaktiga försök som taket tillåter och kontrollerar att de besvaras som vanligt (401).
    private static async Task UseUpTheLimitAsync(HttpClient client)
    {
        for (var attempt = 1; attempt <= Limit; attempt++)
        {
            var response = await client.PostAsJsonAsync("/api/auth/login", WrongLogin);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    // Försöket efter taket får 429, med ett svar på svenska och besked om hur länge man ska vänta.
    [Fact]
    public async Task AttemptOverTheLimit_Returns429InSwedishWithRetryAfter()
    {
        var client = ClientFrom("203.0.113.1");
        await UseUpTheLimitAsync(client);

        var response = await client.PostAsJsonAsync("/api/auth/login", WrongLogin);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("För många inloggningsförsök", problem.GetProperty("title").GetString());
        Assert.Equal("Vänta en minut och försök igen.", problem.GetProperty("detail").GetString());
        Assert.InRange(response.Headers.RetryAfter?.Delta?.TotalSeconds ?? 0, 1, 60);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    // Taket gäller även rätt lösenord. Annars hade svaret avslöjat vilket försök som var rätt.
    [Fact]
    public async Task OverTheLimit_EvenTheRightPasswordIsRefused()
    {
        var client = ClientFrom("203.0.113.2");
        await UseUpTheLimitAsync(client);

        var response = await client.PostAsJsonAsync("/api/auth/login", RightLogin);
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.DoesNotContain("accessToken", text);
    }

    // Varje avsändare har sin egen räknare. Att en har nått taket stänger inte ute en annan.
    [Fact]
    public async Task AnotherSender_IsNotAffected()
    {
        await UseUpTheLimitAsync(ClientFrom("203.0.113.3"));

        var response = await ClientFrom("203.0.113.4").PostAsJsonAsync("/api/auth/login", RightLogin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // Det går inte att smita undan genom att hitta på en ny adress i X-Forwarded-For. Den rubriken läses inte alls.
    [Fact]
    public async Task ChangingXForwardedFor_DoesNotGiveANewCounter()
    {
        var client = ClientFrom("203.0.113.5");
        await UseUpTheLimitAsync(client);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(WrongLogin) };
        request.Headers.Add("X-Forwarded-For", "203.0.113.99");
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    // Anrop utan adress, eller med något som inte kan vara en adress, delar ett gemensamt fack.
    // Den som stryker rubriken får alltså inte ett eget, oräknat fack.
    [Fact]
    public async Task MissingOrOddAddress_SharesOneCounter()
    {
        var withoutAddress = _api.CreateClient();
        withoutAddress.DefaultRequestHeaders.Add(ProxyKeyMiddleware.HeaderName, Key);
        await UseUpTheLimitAsync(withoutAddress);

        var response = await ClientFrom(new string('9', 60)).PostAsJsonAsync("/api/auth/login", WrongLogin);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    // Försök som stoppas av taket når aldrig inloggningen och räknas därför inte mot kontospärren (MB-6).
    // Tre fel räknas, två stoppas. Hade alla fem räknats skulle kontot vara låst och rätt lösenord ge 401.
    [Fact]
    public async Task AttemptsStoppedByTheLimit_DoNotCountTowardsTheAccountLock()
    {
        var wrongPasswordForARealAccount = new { employeeNumber = "2003", password = "fel-losenord" };
        var client = ClientFrom("203.0.113.6");

        for (var attempt = 1; attempt <= Limit + 2; attempt++)
        {
            var refused = await client.PostAsJsonAsync("/api/auth/login", wrongPasswordForARealAccount);
            Assert.Equal(attempt <= Limit ? HttpStatusCode.Unauthorized : HttpStatusCode.TooManyRequests, refused.StatusCode);
        }

        var response = await ClientFrom("203.0.113.7").PostAsJsonAsync("/api/auth/login",
            new { employeeNumber = "2003", password = ApiFactory.TestPassword });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // Taket gäller bara inloggningen. Andra adresser går att anropa hur många gånger som helst.
    [Fact]
    public async Task OtherEndpoints_AreNotLimited()
    {
        var client = ClientFrom("203.0.113.8");

        for (var call = 1; call <= Limit + 3; call++)
        {
            var response = await client.GetAsync("/api/workplaces/1/issues");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }
}
