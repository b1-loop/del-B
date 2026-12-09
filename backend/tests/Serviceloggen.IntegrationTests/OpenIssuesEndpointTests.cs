using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Serviceloggen.IntegrationTests;

// Testar GET /api/workplaces/{id}/issues genom hela kedjan: token, controller, IssueService,
// databasen och felhanteringen. Testerna bevisar US-1.4 (se öppna problem), US-5.2 (bara min arbetsplats)
// och den del av MB-3 som gäller att läsa en annan arbetsplats problem.
// Testkontona kommer från seed-datan: Ida (1001) och Anton (1002) arbetar på fartyget, Omar (2001) i terminalen.
[Collection(ApiCollection.Name)]
public class OpenIssuesEndpointTests
{
    private readonly ApiFactory _factory;

    public OpenIssuesEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // US-1.4, första kriteriet: personal ser de öppna problemen på sin arbetsplats, återkommande först.
    [Fact]
    public async Task GetOpenIssues_StaffOnOwnShip_ReturnsOpenIssuesWithRecurringFirst()
    {
        // Givet: Ida är inloggad och arbetar på fartyget.
        var client = await _factory.CreateClientForAsync("1001");
        var shipId = await GetOwnWorkplaceIdAsync(client);

        // När: hon hämtar fartygets öppna problem.
        var response = await client.GetAsync($"/api/workplaces/{shipId}/issues");

        // Så: svaret är 200, och det återkommande problemet i hytt 7312 står först.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var issues = await ReadListAsync(response);
        var first = issues[0];
        Assert.Equal("Hytt 7312", first.GetProperty("location").GetString());
        Assert.True(first.GetProperty("isRecurring").GetBoolean());

        // Så: raden har det som kortet i startvyn visar, bland annat när problemet loggades (andra kriteriet).
        Assert.Equal("Hytt", first.GetProperty("categoryName").GetString());
        Assert.Equal("Ida", first.GetProperty("createdByName").GetString());
        Assert.True(first.GetProperty("id").GetInt32() > 0);
        Assert.True(first.GetProperty("createdAt").GetDateTime() < DateTime.UtcNow);

        // Så: butiksproblemet från en tidigare avgång finns kvar i listan (andra kriteriet),
        // och det stängda wifi-problemet finns inte där (tredje kriteriet).
        var locations = Locations(issues);
        Assert.Contains("Butik däck 7", locations);
        Assert.DoesNotContain("Lounge däck 9", locations);
    }

    // US-5.2, första kriteriet: den som arbetar på fartyget ser bara fartygets problem.
    [Fact]
    public async Task GetOpenIssues_StaffOnOwnShip_ContainsNoTerminalIssues()
    {
        var client = await _factory.CreateClientForAsync("1001");
        var shipId = await GetOwnWorkplaceIdAsync(client);

        var issues = await ReadListAsync(await client.GetAsync($"/api/workplaces/{shipId}/issues"));

        var locations = Locations(issues);
        Assert.DoesNotContain("Incheckning fil 3", locations);
        Assert.DoesNotContain("Vänthall plan 1", locations);
    }

    // US-1.7, andra kriteriet: terminalpersonal ser bara terminalens problem och inte fartygens.
    [Fact]
    public async Task GetOpenIssues_StaffInTerminal_ReturnsOnlyTerminalIssues()
    {
        var client = await _factory.CreateClientForAsync("2001");
        var terminalId = await GetOwnWorkplaceIdAsync(client);

        var issues = await ReadListAsync(await client.GetAsync($"/api/workplaces/{terminalId}/issues"));

        var locations = Locations(issues);
        Assert.Contains("Incheckning fil 3", locations);
        Assert.Contains("Vänthall plan 1", locations);
        Assert.DoesNotContain("Hytt 7312", locations);
        Assert.DoesNotContain("Butik däck 7", locations);
    }

    // Skiftledaren ser samma lista som personalen på sin arbetsplats.
    [Fact]
    public async Task GetOpenIssues_ShiftLeaderOnOwnShip_Returns200()
    {
        var client = await _factory.CreateClientForAsync("1002");
        var shipId = await GetOwnWorkplaceIdAsync(client);

        var response = await client.GetAsync($"/api/workplaces/{shipId}/issues");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Hytt 7312", Locations(await ReadListAsync(response)));
    }

    // MB-3 och US-5.2: Ida byter id i adressen till terminalens och nekas med 403.
    // Svaret är ett ProblemDetails och innehåller inget av terminalens problem.
    [Fact]
    public async Task GetOpenIssues_ShipStaffAsksForTerminal_Returns403WithoutAnyIssues()
    {
        // Givet: Ida är inloggad på fartyget, och vi vet terminalens id (Omars arbetsplats).
        var ida = await _factory.CreateClientForAsync("1001");
        var terminalId = await GetOwnWorkplaceIdAsync(await _factory.CreateClientForAsync("2001"));

        // När: Ida anropar terminalens lista.
        var response = await ida.GetAsync($"/api/workplaces/{terminalId}/issues");

        // Så: anropet nekas med 403 i formatet ProblemDetails, med en text på svenska.
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<JsonElement>(text);
        Assert.Equal("Åtkomst nekad", problem.GetProperty("title").GetString());
        Assert.Contains("behörighet", problem.GetProperty("detail").GetString());

        // Så: inget av terminalens problem har läckt ut i svaret.
        Assert.DoesNotContain("Incheckning", text);
        Assert.DoesNotContain("Vänthall", text);
    }

    // Samma sak åt andra hållet: Omar i terminalen får inte se fartygets problem.
    [Fact]
    public async Task GetOpenIssues_TerminalStaffAsksForShip_Returns403()
    {
        var omar = await _factory.CreateClientForAsync("2001");
        var shipId = await GetOwnWorkplaceIdAsync(await _factory.CreateClientForAsync("1001"));

        var response = await omar.GetAsync($"/api/workplaces/{shipId}/issues");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("Hytt 7312", await response.Content.ReadAsStringAsync());
    }

    // MB-3: en arbetsplats som inte finns ger samma 403 som en annans arbetsplats,
    // så att det inte går att ta reda på vilka arbetsplatser som finns genom att prova id-nummer.
    [Fact]
    public async Task GetOpenIssues_WorkplaceThatDoesNotExist_Returns403()
    {
        var client = await _factory.CreateClientForAsync("1001");

        var response = await client.GetAsync("/api/workplaces/999999/issues");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Behörighetsmatrisen: admin ser inga problem. Ruttansvarig (3001) nekas tills US-5.2 (#23) är byggd.
    [Theory]
    [InlineData("9001")]
    [InlineData("3001")]
    public async Task GetOpenIssues_RoleWithoutWorkplace_Returns403(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);
        var shipId = await GetOwnWorkplaceIdAsync(await _factory.CreateClientForAsync("1001"));

        var response = await client.GetAsync($"/api/workplaces/{shipId}/issues");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Utan token går det inte att läsa några problem alls (401).
    [Fact]
    public async Task GetOpenIssues_WithoutToken_Returns401()
    {
        // Id hämtas med en inloggad klient, men själva anropet görs utan token.
        var shipId = await GetOwnWorkplaceIdAsync(await _factory.CreateClientForAsync("1001"));
        var anonymous = _factory.CreateClient();

        var response = await anonymous.GetAsync($"/api/workplaces/{shipId}/issues");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Hjälpmetod: frågar API:t vilken arbetsplats den inloggade användaren hör till.
    // Id-numren delas ut av databasen, så testerna ska inte anta att fartyget har id 1.
    private static async Task<int> GetOwnWorkplaceIdAsync(HttpClient client)
    {
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        return me.GetProperty("workplaceId").GetInt32();
    }

    // Hjälpmetod: läser svaret som en lista av JSON-objekt.
    private static async Task<List<JsonElement>> ReadListAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.EnumerateArray().ToList();
    }

    // Hjälpmetod: plockar ut platserna ur listan, så att testerna kan fråga "finns hytt 7312 med?".
    private static List<string?> Locations(List<JsonElement> issues)
    {
        return issues.Select(issue => issue.GetProperty("location").GetString()).ToList();
    }
}
