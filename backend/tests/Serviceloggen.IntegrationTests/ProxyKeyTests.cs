using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Serviceloggen.Api.Security;

namespace Serviceloggen.IntegrationTests;

// Testar att API:t bara tar emot anrop som bär den delade nyckeln när en nyckel är inställd.
// Bakgrunden är säkerhetsgenomgången (docs/sakerhet): API:t gick att anropa direkt, förbi appens webbserver (nginx).
//
// Testerna startar en egen kopia av API:t med inställningen Proxy:Key satt. Den delar databas med de andra
// testklasserna, men inget test här ändrar något. De andra testklasserna kör utan nyckel, och bevisar därmed
// det andra läget: utan inställd nyckel fungerar allt som förut.
[Collection(ApiCollection.Name)]
public class ProxyKeyTests : IDisposable
{
    private const string Key = "en-pahittad-nyckel-bara-for-tester";

    // En kopia av API:t där nyckeln krävs. WithWebHostBuilder behåller allt från ApiFactory och lägger till en inställning.
    private readonly WebApplicationFactory<Program> _protectedApi;

    public ProxyKeyTests(ApiFactory factory)
    {
        _protectedApi = factory.WithWebHostBuilder(builder => builder.UseSetting("Proxy:Key", Key));
    }

    public void Dispose() => _protectedApi.Dispose();

    // Hjälpmetod: en klient som skickar nyckeln i varje anrop, så som nginx gör. Null betyder ingen nyckel.
    private HttpClient ClientWithKey(string? key)
    {
        var client = _protectedApi.CreateClient();
        if (key is not null)
        {
            client.DefaultRequestHeaders.Add(ProxyKeyMiddleware.HeaderName, key);
        }

        return client;
    }

    private static object ValidLogin => new { employeeNumber = "1001", password = ApiFactory.TestPassword };

    // Med rätt nyckel fungerar allt som vanligt: inloggningen går igenom och ger en token.
    [Fact]
    public async Task WithTheRightKey_LoginWorksAsUsual()
    {
        var response = await ClientWithKey(Key).PostAsJsonAsync("/api/auth/login", ValidLogin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // Utan nyckel stoppas anropet med 403, även med rätt anställningsnummer och lösenord.
    // Den som anropar API:t direkt kommer alltså inte ens fram till inloggningen.
    [Fact]
    public async Task WithoutKey_EvenAValidLoginIsRefused()
    {
        var response = await ClientWithKey(null).PostAsJsonAsync("/api/auth/login", ValidLogin);
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("API:t tar bara emot anrop som kommer genom appen.", JsonSerializer.Deserialize<JsonElement>(text).GetProperty("detail").GetString());
        Assert.DoesNotContain("accessToken", text);
    }

    // Fel nyckel, tom nyckel, nästan rätt nyckel och nyckeln skickad två gånger ger alla 403.
    [Theory]
    [InlineData("fel-nyckel")]
    [InlineData("")]
    [InlineData("en-pahittad-nyckel-bara-for-tester ")]
    [InlineData("en-pahittad-nyckel-bara-for-teste")]
    [InlineData("EN-PAHITTAD-NYCKEL-BARA-FOR-TESTER")]
    public async Task WithTheWrongKey_IsRefused(string wrongKey)
    {
        var client = _protectedApi.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation(ProxyKeyMiddleware.HeaderName, wrongKey);

        var response = await client.PostAsJsonAsync("/api/auth/login", ValidLogin);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task WithTheKeySentTwice_IsRefused()
    {
        var client = _protectedApi.CreateClient();
        client.DefaultRequestHeaders.Add(ProxyKeyMiddleware.HeaderName, new[] { Key, Key });

        var response = await client.PostAsJsonAsync("/api/auth/login", ValidLogin);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Nyckeln ersätter inte inloggningen. Med rätt nyckel men utan token blir det 401, precis som förut.
    [Fact]
    public async Task TheKeyDoesNotReplaceLogin_ProtectedAddressStillNeedsAToken()
    {
        var response = await ClientWithKey(Key).GetAsync("/api/workplaces/1/issues");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // En giltig token räcker inte heller utan nyckeln: en stulen token går inte att använda direkt mot API:t.
    [Fact]
    public async Task AValidTokenWithoutTheKey_IsRefused()
    {
        var login = await ClientWithKey(Key).PostAsJsonAsync("/api/auth/login", ValidLogin);
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();

        var direct = ClientWithKey(null);
        direct.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var response = await direct.GetAsync("/api/me/workplace");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Hälsokontrollen är undantagen, eftersom Render anropar den direkt och utan nyckel.
    [Fact]
    public async Task HealthCheck_WorksWithoutKey()
    {
        var response = await ClientWithKey(null).GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("{\"status\":\"ok\"}", await response.Content.ReadAsStringAsync());
    }

    // Undantaget gäller bara just den adressen, inte allt som börjar likadant.
    [Theory]
    [InlineData("/api/health/")]
    [InlineData("/api/health/x")]
    [InlineData("/api/healthx")]
    public async Task OnlyTheExactHealthAddressIsExempt(string path)
    {
        var response = await ClientWithKey(null).GetAsync(path);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Svaret som nekas bär samma säkerhetsrubriker som alla andra svar.
    [Fact]
    public async Task RefusedResponse_HasTheSecurityHeaders()
    {
        var response = await ClientWithKey(null).GetAsync("/api/workplaces/1/issues");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }
}
