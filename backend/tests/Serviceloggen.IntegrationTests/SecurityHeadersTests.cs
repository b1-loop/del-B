using System.Net;

namespace Serviceloggen.IntegrationTests;

// Testar att API:t skickar sina säkerhetsrubriker på alla svar, även på dem som nekas.
// Bakgrunden är säkerhetsgenomgången (docs/sakerhet): svaren saknade Cache-Control,
// så listor med problem kunde bli kvar i webbläsarens cache på en delad dator.
[Collection(ApiCollection.Name)]
public class SecurityHeadersTests
{
    private readonly ApiFactory _factory;

    public SecurityHeadersTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Ett lyckat svar med data: listan över öppna problem får inte sparas.
    [Fact]
    public async Task AuthenticatedResponse_IsNotStoredAndNotSniffed()
    {
        var staff = await _factory.CreateClientForAsync("1001");

        var response = await staff.GetAsync("/api/me/workplace");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertSecurityHeaders(response);
    }

    // Rubrikerna ska finnas även när svaret är ett nej: utan token (401), fel roll (403),
    // en adress som inte finns (404) och en metod som inte finns (405).
    [Theory]
    [InlineData("GET", "/api/workplaces/1/issues", null, HttpStatusCode.Unauthorized)]
    [InlineData("GET", "/api/me/workplaces", "1001", HttpStatusCode.Forbidden)]
    [InlineData("GET", "/api/finns-inte", "1001", HttpStatusCode.NotFound)]
    [InlineData("DELETE", "/api/issues/1", "1001", HttpStatusCode.MethodNotAllowed)]
    public async Task RefusedResponse_AlsoHasTheHeaders(string method, string path, string? employeeNumber, HttpStatusCode expected)
    {
        var client = employeeNumber is null ? _factory.CreateClient() : await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(expected, response.StatusCode);
        AssertSecurityHeaders(response);
    }

    // Den öppna hälsokontrollen följer samma regel. Det finns ingen anledning att göra undantag.
    [Fact]
    public async Task HealthResponse_HasTheHeaders()
    {
        var response = await _factory.CreateClient().GetAsync("/api/health");

        AssertSecurityHeaders(response);
    }

    // Hjälpmetod: svaret säger "spara inte" och "gissa inte innehållstyp", och varje rubrik finns exakt en gång.
    private static void AssertSecurityHeaders(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.NoStore, "Cache-Control: no-store saknas.");
        Assert.Equal(new[] { "nosniff" }, response.Headers.GetValues("X-Content-Type-Options"));
    }
}