using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// Testar US-1.7 genom hela kedjan: ett problem som loggas i en terminal kopplas till terminalen
// och inte till någon avgång (KF-3), och terminalens personal ser bara terminalens problem.
//
// Klassen skapar en egen rutt, "Testrutt Hamn", med två arbetsplatser: fartyget "M/S Testhamn", som är ute
// på en avgång när testerna körs, och terminalen "Testterminal Hamn". Det är med flit de ligger på samma rutt.
// Det svåra fallet är inte en terminal där inget händer, utan en terminal vars rutt har en pågående avgång:
// problemet i terminalen ska ändå inte få den avgången.
// Kontona 7401 (terminalen) och 7402 (fartyget) har samma testlösenord som seed-kontona.
[Collection(ApiCollection.Name)]
public class LogIssueInTerminalTests : IAsyncLifetime
{
    private const string TestRouteName = "Testrutt Hamn";
    private const string TerminalStaffNumber = "7401";
    private const string ShipStaffNumber = "7402";

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _terminalId;
    private int _shipId;
    private int _ongoingDepartureId;

    public LogIssueInTerminalTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets rutt, fartyg, terminal, avgång och två konton om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var existingTerminalStaff = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == TerminalStaffNumber);
        if (existingTerminalStaff is not null)
        {
            _terminalId = existingTerminalStaff.WorkplaceId!.Value;
            _shipId = await db.Users.Where(user => user.EmployeeNumber == ShipStaffNumber).Select(user => user.WorkplaceId!.Value).SingleAsync();
            _ongoingDepartureId = await db.Departures.Where(departure => departure.ShipId == _shipId).Select(departure => departure.Id).SingleAsync();
            return;
        }

        // Rutten sparas först, eftersom arbetsplatserna behöver dess id.
        var route = new Route(TestRouteName);
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testhamn");
        var terminal = new Workplace(route.Id, WorkplaceType.Terminal, "Testterminal Hamn");
        db.Workplaces.AddRange(ship, terminal);
        await db.SaveChangesAsync();

        // Fartyget gick för en timme sedan och kommer fram om sex timmar, så avgången pågår under hela testkörningen.
        var departure = new Departure(route.Id, ship.Id, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(6), Departure.NewPublicCode());
        db.Departures.Add(departure);

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        db.Users.AddRange(
            new User(TerminalStaffNumber, "Testhamn", UserRole.Staff, terminal.Id, hasher.Hash(ApiFactory.TestPassword)),
            new User(ShipStaffNumber, "Testdäck", UserRole.Staff, ship.Id, hasher.Hash(ApiFactory.TestPassword)));
        await db.SaveChangesAsync();

        _terminalId = terminal.Id;
        _shipId = ship.Id;
        _ongoingDepartureId = departure.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // US-1.7, första kriteriet: ett problem som loggas i terminalen kopplas till terminalen och inte till någon avgång,
    // fast ett fartyg på samma rutt är ute på en avgång just då.
    [Fact]
    public async Task LogIssue_InTerminalWhileShipOnSameRouteIsAtSea_SavesIssueOnTerminalWithoutDeparture()
    {
        var terminalStaff = await _factory.CreateClientForAsync(TerminalStaffNumber);

        // Givet: det pågår en avgång på rutten. Fartygets översikt visar den.
        var shipStaff = await _factory.CreateClientForAsync(ShipStaffNumber);
        var shipOverview = await shipStaff.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_shipId}");
        Assert.Equal(_ongoingDepartureId, shipOverview.GetProperty("ongoingDeparture").GetProperty("id").GetInt32());

        // När: personalen i terminalen loggar ett problem, t.ex. en felvänd skylt.
        var response = await terminalStaff.PostAsJsonAsync($"/api/workplaces/{_terminalId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(terminalStaff, "Skyltning"),
            severity = "Medium",
            location = "Testhall 401",
            description = "Skylten är felvänd."
        });

        // Så: problemet sparas, på terminalen.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var issueId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var issue = await terminalStaff.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.Equal("Testterminal Hamn", issue.GetProperty("workplaceName").GetString());
        Assert.Equal("Testhamn", issue.GetProperty("createdByName").GetString());

        // Så: i databasen hör problemet till terminalen och har ingen avgång.
        var saved = await GetSavedIssueAsync(issueId);
        Assert.Equal(_terminalId, saved.WorkplaceId);
        Assert.Null(saved.DepartureId);
    }

    // Jämförelsen som visar att det är arbetsplatsen som avgör: samma anrop från fartyget, i samma stund,
    // ger ett problem som är kopplat till den pågående avgången (US-1.1).
    [Fact]
    public async Task LogIssue_OnShipAtSeaOnSameRoute_SavesIssueWithTheOngoingDeparture()
    {
        var shipStaff = await _factory.CreateClientForAsync(ShipStaffNumber);

        var response = await shipStaff.PostAsJsonAsync($"/api/workplaces/{_shipId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(shipStaff, "Hytt"),
            severity = "Medium",
            location = "Testhytt 402",
            description = "Fönstret går inte att stänga."
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var issueId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var saved = await GetSavedIssueAsync(issueId);
        Assert.Equal(_shipId, saved.WorkplaceId);
        Assert.Equal(_ongoingDepartureId, saved.DepartureId);
    }

    // En terminal har aldrig någon pågående avgång i sin översikt, så formuläret visar bara terminalen och rutten.
    [Fact]
    public async Task GetWorkplace_Terminal_HasNoOngoingDeparture()
    {
        var terminalStaff = await _factory.CreateClientForAsync(TerminalStaffNumber);

        var overview = await terminalStaff.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_terminalId}");

        Assert.Equal("Terminal", overview.GetProperty("type").GetString());
        Assert.Equal("Testterminal Hamn", overview.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, overview.GetProperty("ongoingDeparture").ValueKind);
    }

    // US-1.7, andra kriteriet: terminalens personal ser terminalens problem och inte fartygets,
    // och fartygets personal ser inte terminalens. Det gäller även problem som nyss har loggats.
    [Fact]
    public async Task GetOpenIssues_AfterLoggingOnBothWorkplaces_EachSeesOnlyItsOwn()
    {
        var terminalStaff = await _factory.CreateClientForAsync(TerminalStaffNumber);
        var shipStaff = await _factory.CreateClientForAsync(ShipStaffNumber);

        // Givet: ett problem loggas i terminalen och ett på fartyget.
        await terminalStaff.PostAsJsonAsync($"/api/workplaces/{_terminalId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(terminalStaff, "Toalett"),
            severity = "Medium",
            location = "Testhall 403",
            description = "Handtorken fungerar inte."
        });
        await shipStaff.PostAsJsonAsync($"/api/workplaces/{_shipId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(shipStaff, "Butik"),
            severity = "Medium",
            location = "Testbutik 404",
            description = "Kassan startar inte."
        });

        // När: var och en hämtar sin lista.
        var terminalList = await terminalStaff.GetStringAsync($"/api/workplaces/{_terminalId}/issues");
        var shipList = await shipStaff.GetStringAsync($"/api/workplaces/{_shipId}/issues");

        // Så: var och en ser sitt eget problem och inte den andras.
        Assert.Contains("Testhall 403", terminalList);
        Assert.DoesNotContain("Testbutik 404", terminalList);
        Assert.Contains("Testbutik 404", shipList);
        Assert.DoesNotContain("Testhall 403", shipList);
    }

    // Att arbetsplatserna ligger på samma rutt ger ingen rätt att logga på den andra (MB-3).
    // Personalen i terminalen kan inte logga på fartyget, och inget sparas.
    [Fact]
    public async Task LogIssue_TerminalStaffOnShipOnSameRoute_Returns403AndSavesNothing()
    {
        var terminalStaff = await _factory.CreateClientForAsync(TerminalStaffNumber);
        var countBefore = await CountIssuesAsync(_shipId);

        var response = await terminalStaff.PostAsJsonAsync($"/api/workplaces/{_shipId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(terminalStaff, "Hytt"),
            severity = "Medium",
            location = "Smyghytt",
            description = "Ska inte sparas."
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(countBefore, await CountIssuesAsync(_shipId));
    }

    // Hjälpmetod: slår upp id för en kategori genom API:t, som formuläret gör.
    private static async Task<int> GetCategoryIdAsync(HttpClient client, string name)
    {
        var categories = await client.GetFromJsonAsync<JsonElement>("/api/categories");
        return categories.EnumerateArray()
            .Single(category => category.GetProperty("name").GetString() == name)
            .GetProperty("id").GetInt32();
    }

    // Hjälpmetod: läser arbetsplats och avgång för ett sparat problem, direkt i databasen.
    // Avgången lämnas aldrig ut av API:t, så den går bara att kontrollera här.
    private async Task<(int WorkplaceId, int? DepartureId)> GetSavedIssueAsync(int issueId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.Issues
            .Where(issue => issue.Id == issueId)
            .Select(issue => new { issue.WorkplaceId, issue.DepartureId })
            .SingleAsync();
        return (row.WorkplaceId, row.DepartureId);
    }

    // Hjälpmetod: räknar alla problem på en arbetsplats direkt i databasen.
    private async Task<int> CountIssuesAsync(int workplaceId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Issues.CountAsync(issue => issue.WorkplaceId == workplaceId);
    }
}
