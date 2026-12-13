using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Serviceloggen.IntegrationTests;

// Testar GET /api/me/workplace genom hela kedjan. Endpointen ger rubriken i startvyn:
// vilken arbetsplats jag är på och vilken avgång som pågår.
// Testkontona kommer från seed-datan: Ida (1001) på fartyget, Omar (2001) i terminalen,
// Sara (3001) är ruttansvarig och 9001 är admin.
[Collection(ApiCollection.Name)]
public class MyWorkplaceEndpointTests
{
    private readonly ApiFactory _factory;

    public MyWorkplaceEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // US-5.1, första kriteriet: efter inloggning får jag det som startvyn för min arbetsplats behöver.
    [Fact]
    public async Task GetMyWorkplace_ShipStaff_ReturnsTheShip()
    {
        var client = await _factory.CreateClientForAsync("1001");

        var response = await client.GetAsync("/api/me/workplace");

        // Så: svaret gäller fartyget, och typen kommer som text, inte som en siffra.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("M/S Nordvåg", body.GetProperty("name").GetString());
        Assert.Equal("Ship", body.GetProperty("type").GetString());
        Assert.Equal("Göteborg–Frederikshavn", body.GetProperty("routeName").GetString());

        // Så: id är samma arbetsplats som står i token.
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(me.GetProperty("workplaceId").GetInt32(), body.GetProperty("id").GetInt32());

        // Om en avgång pågår beror på när testet körs. Därför kontrolleras bara att svaret hänger ihop:
        // finns en avgång så pågår den just nu. De exakta gränserna testas i WorkplaceRepositoryTests.
        var departure = body.GetProperty("ongoingDeparture");
        if (departure.ValueKind != JsonValueKind.Null)
        {
            var now = DateTime.UtcNow;
            Assert.True(departure.GetProperty("departsAt").GetDateTime() <= now);
            Assert.True(now < departure.GetProperty("arrivesAt").GetDateTime().AddMinutes(1));
        }
    }

    // US-1.7: terminalpersonal får terminalen, och den har ingen avgång.
    [Fact]
    public async Task GetMyWorkplace_TerminalStaff_ReturnsTheTerminalWithoutDeparture()
    {
        var client = await _factory.CreateClientForAsync("2001");

        var body = await client.GetFromJsonAsync<JsonElement>("/api/me/workplace");

        Assert.Equal("Terminal Göteborg", body.GetProperty("name").GetString());
        Assert.Equal("Terminal", body.GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("ongoingDeparture").ValueKind);
    }

    // Behörighetsmatrisen: endpointen är för personal och skiftledare.
    // Ruttansvarig och admin har ingen arbetsplats och får 403 som ProblemDetails.
    [Theory]
    [InlineData("3001")]
    [InlineData("9001")]
    public async Task GetMyWorkplace_RoleWithoutWorkplace_Returns403(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.GetAsync("/api/me/workplace");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Åtkomst nekad", problem.GetProperty("title").GetString());
    }

    // Utan token: 401.
    [Fact]
    public async Task GetMyWorkplace_WithoutToken_Returns401()
    {
        var response = await _factory.CreateClient().GetAsync("/api/me/workplace");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
