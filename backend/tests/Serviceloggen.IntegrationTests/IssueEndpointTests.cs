using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Serviceloggen.IntegrationTests;

// Testar GET /api/issues/{id} genom hela kedjan: token, controller, IssueService, databasen och felhanteringen.
// Testerna bevisar det första kriteriet i MB-3: den som byter id i anropet till ett problem
// på en annan arbetsplats nekas med 403.
// Testkontona kommer från seed-datan: Ida (1001) och Anton (1002) arbetar på fartyget, Omar (2001) i terminalen,
// Sara (3001) är ruttansvarig för rutten och 9001 är admin.
[Collection(ApiCollection.Name)]
public class IssueEndpointTests
{
    private readonly ApiFactory _factory;

    public IssueEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Wireframe V4: personal läser ett problem på sin egen arbetsplats, med beskrivning och historik.
    [Fact]
    public async Task GetIssue_StaffOnOwnShip_ReturnsIssueWithHistory()
    {
        // Givet: Ida är inloggad på fartyget, och vi vet id för det öppna problemet i hytt 7312.
        var ida = await _factory.CreateClientForAsync("1001");
        var issueId = await FindOpenIssueIdAsync("1001", "Hytt 7312");

        // När: hon hämtar problemet.
        var response = await ida.GetAsync($"/api/issues/{issueId}");

        // Så: svaret är 200 med problemets uppgifter. Status och typ skickas som text, inte som siffror.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var issue = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(issueId, issue.GetProperty("id").GetInt32());
        Assert.Equal("Hytt 7312", issue.GetProperty("location").GetString());
        Assert.Equal("Hytt", issue.GetProperty("categoryName").GetString());
        Assert.Equal("M/S Nordvåg", issue.GetProperty("workplaceName").GetString());
        Assert.Equal("Låset på hyttdörren går inte att låsa inifrån.", issue.GetProperty("description").GetString());
        Assert.Equal("Open", issue.GetProperty("status").GetString());
        Assert.True(issue.GetProperty("isRecurring").GetBoolean());
        Assert.Equal("Ida", issue.GetProperty("createdByName").GetString());

        // Så: historiken har två rader, äldst först: Ida loggade, sedan kommenterade Anton.
        var history = issue.GetProperty("history").EnumerateArray().ToList();
        Assert.Equal(2, history.Count);
        Assert.Equal("Created", history[0].GetProperty("type").GetString());
        Assert.Equal("Ida", history[0].GetProperty("userName").GetString());
        Assert.Equal("Comment", history[1].GetProperty("type").GetString());
        Assert.Equal("Anton", history[1].GetProperty("userName").GetString());
        Assert.Equal("Tekniker kallad. Gästen har fått byta hytt.", history[1].GetProperty("comment").GetString());
    }

    // Skiftledaren på samma arbetsplats får läsa samma problem.
    [Fact]
    public async Task GetIssue_ShiftLeaderOnOwnShip_Returns200()
    {
        var anton = await _factory.CreateClientForAsync("1002");
        var issueId = await FindOpenIssueIdAsync("1001", "Hytt 7312");

        var response = await anton.GetAsync($"/api/issues/{issueId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // MB-3, första kriteriet: Ida arbetar på fartyget och anropar ett problem i terminalen. Det nekas med 403,
    // och svaret innehåller ingenting ur problemet.
    [Fact]
    public async Task GetIssue_ShipStaffAsksForTerminalIssue_Returns403WithoutTheIssue()
    {
        // Givet: Ida är inloggad på fartyget, och vi vet id för ett problem i terminalen (hämtat som Omar).
        var ida = await _factory.CreateClientForAsync("1001");
        var terminalIssueId = await FindOpenIssueIdAsync("2001", "Incheckning fil 3");

        // När: Ida anropar terminalens problem.
        var response = await ida.GetAsync($"/api/issues/{terminalIssueId}");

        // Så: anropet nekas med 403 i formatet ProblemDetails, med en text på svenska.
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<JsonElement>(text);
        Assert.Equal("Åtkomst nekad", problem.GetProperty("title").GetString());
        Assert.Contains("behörighet", problem.GetProperty("detail").GetString());

        // Så: varken platsen, arbetsplatsen eller den som loggade har läckt ut i svaret.
        Assert.DoesNotContain("Incheckning", text);
        Assert.DoesNotContain("Terminal", text);
        Assert.DoesNotContain("Omar", text);
    }

    // Samma sak åt andra hållet: Omar i terminalen får inte läsa ett problem på fartyget.
    [Fact]
    public async Task GetIssue_TerminalStaffAsksForShipIssue_Returns403()
    {
        var omar = await _factory.CreateClientForAsync("2001");
        var shipIssueId = await FindOpenIssueIdAsync("1001", "Hytt 7312");

        var response = await omar.GetAsync($"/api/issues/{shipIssueId}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("Hytt 7312", await response.Content.ReadAsStringAsync());
    }

    // Beslut 35: ett problem som inte finns ger exakt samma svar som ett problem på en annan arbetsplats.
    // Den som provar id-nummer kan därför inte se vilka som används.
    [Fact]
    public async Task GetIssue_IssueThatDoesNotExist_ReturnsSameResponseAsOtherWorkplace()
    {
        var ida = await _factory.CreateClientForAsync("1001");
        var terminalIssueId = await FindOpenIssueIdAsync("2001", "Incheckning fil 3");

        var unknown = await ida.GetAsync("/api/issues/999999");
        var other = await ida.GetAsync($"/api/issues/{terminalIssueId}");

        // Så: samma statuskod, samma rubrik och samma text i båda svaren.
        Assert.Equal(HttpStatusCode.Forbidden, unknown.StatusCode);
        Assert.Equal(other.StatusCode, unknown.StatusCode);
        var unknownProblem = await unknown.Content.ReadFromJsonAsync<JsonElement>();
        var otherProblem = await other.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(otherProblem.GetProperty("title").GetString(), unknownProblem.GetProperty("title").GetString());
        Assert.Equal(otherProblem.GetProperty("detail").GetString(), unknownProblem.GetProperty("detail").GetString());
    }

    // US-5.2: ruttansvarig läser problem på alla arbetsplatser på sin rutt, både fartyget och terminalen.
    [Theory]
    [InlineData("1001", "Hytt 7312")]
    [InlineData("2001", "Incheckning fil 3")]
    public async Task GetIssue_RouteManagerOfTheRoute_Returns200(string ownerEmployeeNumber, string location)
    {
        var sara = await _factory.CreateClientForAsync("3001");
        var issueId = await FindOpenIssueIdAsync(ownerEmployeeNumber, location);

        var response = await sara.GetAsync($"/api/issues/{issueId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var issue = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(location, issue.GetProperty("location").GetString());
    }

    // #87 (beslut 92): admin (9001) får läsa ett problem. Fram till dess sa det här testet 403, enligt Del A:s matris.
    // Hela storyn bevisas i AdminReadAccessTests.
    [Fact]
    public async Task GetIssue_Admin_Returns200()
    {
        var admin = await _factory.CreateClientForAsync("9001");
        var issueId = await FindOpenIssueIdAsync("1001", "Hytt 7312");

        var response = await admin.GetAsync($"/api/issues/{issueId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // Utan token går det inte att läsa något problem (401).
    [Fact]
    public async Task GetIssue_WithoutToken_Returns401()
    {
        var issueId = await FindOpenIssueIdAsync("1001", "Hytt 7312");
        var anonymous = _factory.CreateClient();

        var response = await anonymous.GetAsync($"/api/issues/{issueId}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Inget raderas (KF-4): det finns ingen DELETE för problem. Anropet ger 405, "metoden är inte tillåten",
    // och problemet går att läsa efteråt.
    [Fact]
    public async Task DeleteIssue_ShiftLeaderOnOwnShip_Returns405AndIssueRemains()
    {
        var anton = await _factory.CreateClientForAsync("1002");
        var issueId = await FindOpenIssueIdAsync("1001", "Hytt 7312");

        var response = await anton.DeleteAsync($"/api/issues/{issueId}");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anton.GetAsync($"/api/issues/{issueId}")).StatusCode);
    }

    // Hjälpmetod: tar reda på id för ett öppet problem genom att fråga API:t som någon som får se det.
    // Id-numren delas ut av databasen, så testerna ska inte anta några siffror.
    private async Task<int> FindOpenIssueIdAsync(string employeeNumber, string location)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var workplaceId = me.GetProperty("workplaceId").GetInt32();

        var list = await client.GetFromJsonAsync<JsonElement>($"/api/workplaces/{workplaceId}/issues");
        return list.EnumerateArray()
            .Single(issue => issue.GetProperty("location").GetString() == location)
            .GetProperty("id").GetInt32();
    }
}
