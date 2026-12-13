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

// Testar #87 genom hela kedjan: admin får läsa alla problem med historik, arkivet, mönstren och mätvärdena,
// men får 403 på allt som skriver. Storyn finns inte i Del A och avviker från behörighetsmatrisen (beslut 92).
//
// Klassen har en egen rutt, "Testrutt Adminläs", med fartyget "M/S Testadminläs" och terminalen "Terminal Testadminläs".
// Konton: 7931 (personal på fartyget) och 7932 (skiftledare på fartyget, med ett skift som pågår).
// Admin är seed-datans konto 9001, som inte står som ansvarig för någon rutt och inte har någon arbetsplats.
//
// Problemen läggs in direkt i databasen och ändras aldrig av testerna:
//   Fartyget: "Adminläshytt 1" (öppet, med en kommentar) och "Adminläshytt 2" (stängt).
//   Terminalen: "Adminläsgate" (öppet).
[Collection(ApiCollection.Name)]
public class AdminReadAccessTests : IAsyncLifetime
{
    private const string AdminNumber = "9001";
    private const string StaffNumber = "7931";
    private const string ShiftLeaderNumber = "7932";

    // Ett id som inte finns, varken som arbetsplats eller som rutt.
    private const int MissingId = 999_999;

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _routeId;
    private int _shipId;
    private int _terminalId;
    private int _openShipIssueId;
    private int _shiftId;
    private int _categoryId;

    public AdminReadAccessTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets rutt, arbetsplatser, konton, skift och problem om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        _categoryId = await db.Categories.OrderBy(category => category.Id).Select(category => category.Id).FirstAsync();

        var existingRoute = await db.Routes.SingleOrDefaultAsync(r => r.Name == "Testrutt Adminläs");
        if (existingRoute is null)
        {
            var route = new Route("Testrutt Adminläs");
            db.Routes.Add(route);
            await db.SaveChangesAsync();

            var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testadminläs");
            var terminal = new Workplace(route.Id, WorkplaceType.Terminal, "Terminal Testadminläs");
            db.Workplaces.AddRange(ship, terminal);
            await db.SaveChangesAsync();

            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            var passwordHash = hasher.Hash(ApiFactory.TestPassword);
            var staff = new User(StaffNumber, "Testpersonal Adminläs", UserRole.Staff, ship.Id, passwordHash);
            var shiftLeader = new User(ShiftLeaderNumber, "Testledare Adminläs", UserRole.ShiftLeader, ship.Id, passwordHash);
            db.Users.AddRange(staff, shiftLeader);
            await db.SaveChangesAsync();

            var now = DateTime.UtcNow;
            db.Shifts.Add(new Shift(ship.Id, shiftLeader.Id, now.AddHours(-2), now.AddHours(10)));

            var open = new Issue(ship.Id, departureId: null, _categoryId, staff.Id, "Adminläshytt 1", "Lampan blinkar.", severity: IssueSeverity.High, now.AddHours(-1));
            open.AddComment(shiftLeader.Id, "Tekniker kallad till adminläshytten.", now.AddMinutes(-30));

            var closed = new Issue(ship.Id, departureId: null, _categoryId, staff.Id, "Adminläshytt 2", "Dörren kärvar.", severity: IssueSeverity.Medium, now.AddDays(-3));
            closed.Close(shiftLeader.Id, IssueStatus.Resolved, "Gångjärnet smort.", now.AddDays(-2));

            db.Issues.AddRange(
                open,
                closed,
                new Issue(terminal.Id, departureId: null, _categoryId, staff.Id, "Adminläsgate", "Skylten är släckt.", severity: IssueSeverity.Low, now.AddHours(-3)));
            await db.SaveChangesAsync();

            existingRoute = route;
        }

        _routeId = existingRoute.Id;
        _shipId = await db.Workplaces.Where(workplace => workplace.Name == "M/S Testadminläs").Select(workplace => workplace.Id).SingleAsync();
        _terminalId = await db.Workplaces.Where(workplace => workplace.Name == "Terminal Testadminläs").Select(workplace => workplace.Id).SingleAsync();
        _openShipIssueId = await db.Issues.Where(issue => issue.Location == "Adminläshytt 1").Select(issue => issue.Id).SingleAsync();
        _shiftId = await db.Shifts.Where(shift => shift.WorkplaceId == _shipId).Select(shift => shift.Id).SingleAsync();
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // ---- Kriterium 1: admin ser arbetsplatserna och kan öppna varje arbetsplats problem med historik ----

    // Admin får listan över alla arbetsplatser, också de på rutter som ingen har gjort hen ansvarig för.
    // Här kontrolleras klassens två och seed-datans två. Listan har samma form som ruttansvarigs.
    [Fact]
    public async Task GetWorkplaces_Admin_ListsEveryWorkplaceWithOpenIssueCount()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var list = await admin.GetFromJsonAsync<List<JsonElement>>("/api/me/workplaces");

        var names = list!.Select(workplace => workplace.GetProperty("name").GetString()).ToList();
        Assert.Contains("M/S Testadminläs", names);
        Assert.Contains("Terminal Testadminläs", names);
        Assert.Contains("M/S Nordvåg", names);
        Assert.Contains("Terminal Göteborg", names);

        var ship = list!.Single(workplace => workplace.GetProperty("id").GetInt32() == _shipId);
        Assert.Equal(1, ship.GetProperty("openIssueCount").GetInt32());
        Assert.Equal(_routeId, ship.GetProperty("routeId").GetInt32());
        Assert.Equal("Testrutt Adminläs", ship.GetProperty("routeName").GetString());
    }

    // Admin öppnar både fartyget och terminalen: översikten och de öppna problemen. Det stängda problemet är inte med.
    [Fact]
    public async Task GetWorkplaceAndOpenIssues_Admin_WorksForBothShipAndTerminal()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var ship = await admin.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_shipId}");
        var shipIssues = await admin.GetFromJsonAsync<List<JsonElement>>($"/api/workplaces/{_shipId}/issues");
        var terminal = await admin.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_terminalId}");
        var terminalIssues = await admin.GetFromJsonAsync<List<JsonElement>>($"/api/workplaces/{_terminalId}/issues");

        Assert.Equal("M/S Testadminläs", ship.GetProperty("name").GetString());
        Assert.Equal("Adminläshytt 1", Assert.Single(shipIssues!).GetProperty("location").GetString());
        Assert.Equal("Terminal Testadminläs", terminal.GetProperty("name").GetString());
        Assert.Equal("Adminläsgate", Assert.Single(terminalIssues!).GetProperty("location").GetString());
    }

    // Admin öppnar ett problem och ser historiken: att det loggades och kommentaren. Problemet är öppet,
    // men canCorrect är false, så appen visar ingen knapp för att rätta.
    [Fact]
    public async Task GetIssue_Admin_ShowsTheHistoryAndCannotCorrect()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var issue = await admin.GetFromJsonAsync<JsonElement>($"/api/issues/{_openShipIssueId}");

        Assert.Equal("Adminläshytt 1", issue.GetProperty("location").GetString());
        Assert.Equal("Open", issue.GetProperty("status").GetString());
        Assert.False(issue.GetProperty("canCorrect").GetBoolean());

        var history = issue.GetProperty("history").EnumerateArray().ToList();
        Assert.Equal(new[] { "Created", "Comment" }, history.Select(row => row.GetProperty("type").GetString()));
        Assert.Equal("Tekniker kallad till adminläshytten.", history[1].GetProperty("comment").GetString());
    }

    // Admin söker i arkivet (valet i planen: arkivet ingår) och hittar det stängda problemet med stängningskommentaren.
    [Fact]
    public async Task Search_Admin_FindsClosedIssuesOnAnyWorkplace()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var hits = await admin.GetFromJsonAsync<List<JsonElement>>($"/api/issues/search?workplaceId={_shipId}&q=adminläshytt");

        var hit = Assert.Single(hits!);
        Assert.Equal("Adminläshytt 2", hit.GetProperty("location").GetString());
        Assert.Contains("Gångjärnet smort.", hit.ToString());
    }

    // Admin ser mönstren och mätvärdena för en rutt som hen inte står som ansvarig för (valet i planen).
    [Fact]
    public async Task GetPatternsAndMetrics_Admin_WorksForARouteWithoutBeingItsManager()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var patterns = await admin.GetFromJsonAsync<JsonElement>($"/api/routes/{_routeId}/patterns");
        var filtered = await admin.GetAsync($"/api/routes/{_routeId}/patterns?workplaceId={_terminalId}");
        var metrics = await admin.GetFromJsonAsync<JsonElement>($"/api/routes/{_routeId}/metrics");

        Assert.Equal("Testrutt Adminläs", patterns.GetProperty("routeName").GetString());
        Assert.Equal(3, patterns.GetProperty("totalIssues").GetInt32());
        Assert.Equal(HttpStatusCode.OK, filtered.StatusCode);
        Assert.Equal("Testrutt Adminläs", metrics.GetProperty("routeName").GetString());
    }

    // Det som inte finns ger admin 403, som för alla andra, och inte 404 eller 500.
    // Filtret i mönstervyn får också bara peka på en arbetsplats på rutten: seed-datans fartyg ligger på en annan rutt.
    [Theory]
    [InlineData("/api/workplaces/{missing}")]
    [InlineData("/api/workplaces/{missing}/issues")]
    [InlineData("/api/issues/search?workplaceId={missing}&q=hytt")]
    [InlineData("/api/routes/{missing}/patterns")]
    [InlineData("/api/routes/{missing}/metrics")]
    [InlineData("/api/routes/{route}/patterns?workplaceId={missing}")]
    public async Task Get_AdminAndSomethingThatDoesNotExist_Returns403(string path)
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var response = await admin.GetAsync(Fill(path));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Admin har fortfarande ingen egen arbetsplats och inget skift, och ser inga överlämningar.
    [Theory]
    [InlineData("/api/me/workplace")]
    [InlineData("/api/me/shift")]
    [InlineData("/api/handovers/pending")]
    [InlineData("/api/handovers/sent")]
    public async Task Get_AdminOnWhatBelongsToAWorkplaceRole_StillReturns403(string path)
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var response = await admin.GetAsync(path);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ---- Kriterium 2: admin får 403 på allt som skriver ----

    // Admin försöker logga, kommentera, rätta, stänga, lämna över, kvittera, skicka och ta bort meddelande.
    // Varje anrop har en giltig kropp, så att det är behörigheten som stoppar och inte valideringen.
    // Efteråt är ingenting ändrat: lika många problem, händelser, överlämningar och meddelanden, och problemet är orört.
    [Theory]
    [InlineData("logga")]
    [InlineData("kommentera")]
    [InlineData("rätta")]
    [InlineData("stänga")]
    [InlineData("lämna över")]
    [InlineData("kvittera")]
    [InlineData("skicka meddelande")]
    [InlineData("ta bort meddelande")]
    public async Task Write_Admin_Returns403AndChangesNothing(string action)
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);
        var before = await SnapshotAsync();

        var response = action switch
        {
            "logga" => await admin.PostAsJsonAsync($"/api/workplaces/{_shipId}/issues",
                new { categoryId = _categoryId, location = "Adminförsök", description = "Admin försöker logga.", severity = "Low" }),
            "kommentera" => await admin.PostAsJsonAsync($"/api/issues/{_openShipIssueId}/comments", new { comment = "Admin försöker kommentera." }),
            "rätta" => await admin.PutAsJsonAsync($"/api/issues/{_openShipIssueId}",
                new { categoryId = _categoryId, location = "Adminförsök", description = "Admin försöker rätta.", severity = "Low", version = before.IssueVersion }),
            "stänga" => await admin.PostAsJsonAsync($"/api/issues/{_openShipIssueId}/close",
                new { status = "Resolved", comment = "Admin försöker stänga.", version = before.IssueVersion }),
            "lämna över" => await admin.PostAsJsonAsync($"/api/shifts/{_shiftId}/handover", new { comment = "Admin försöker lämna över." }),
            "kvittera" => await admin.PostAsync("/api/handovers/1/acknowledge", content: null),
            "skicka meddelande" => await admin.PostAsJsonAsync("/api/departures/1/messages", new { text = "Från admin.", visibleFor = "OneHour" }),
            "ta bort meddelande" => await admin.DeleteAsync("/api/messages/1"),
            _ => throw new ArgumentException($"Okänd åtgärd: {action}")
        };

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(before, await SnapshotAsync());
    }

    // ---- Kriterium 3: de andra rollerna ser samma som förut och inget mer ----

    // Personalen på fartyget ser sitt fartyg men inte terminalen på samma rutt, får ingen lista över arbetsplatser
    // och ser varken mönster eller mätvärden. Vägen som admin går har alltså inte öppnats för någon annan.
    [Theory]
    [InlineData(StaffNumber)]
    [InlineData(ShiftLeaderNumber)]
    public async Task Get_StaffAndShiftLeader_SeeTheirOwnWorkplaceAndNothingMore(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/workplaces/{_shipId}/issues")).StatusCode);

        foreach (var path in new[]
        {
            "/api/workplaces/{terminal}",
            "/api/workplaces/{terminal}/issues",
            "/api/issues/search?workplaceId={terminal}&q=gate",
            "/api/me/workplaces",
            "/api/routes/{route}/patterns",
            "/api/routes/{route}/metrics",
        })
        {
            var response = await client.GetAsync(Fill(path));

            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{path} gav {(int)response.StatusCode} för {employeeNumber}");
            Assert.DoesNotContain("Adminläsgate", await response.Content.ReadAsStringAsync());
        }
    }

    // Seed-datans ruttansvariga, Sara (3001), ansvarar inte för den här rutten. Hon får fortfarande 403 på den,
    // och klassens arbetsplatser finns inte i hennes lista.
    [Fact]
    public async Task Get_RouteManagerOfAnotherRoute_StillSeesOnlyHerOwnRoute()
    {
        var sara = await _factory.CreateClientForAsync("3001");

        foreach (var path in new[] { "/api/workplaces/{ship}", "/api/workplaces/{ship}/issues", "/api/routes/{route}/patterns", "/api/routes/{route}/metrics" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await sara.GetAsync(Fill(path))).StatusCode);
        }

        var list = await sara.GetFromJsonAsync<List<JsonElement>>("/api/me/workplaces");
        Assert.DoesNotContain(list!, workplace => workplace.GetProperty("name").GetString()!.Contains("Testadminläs"));
    }

    // Utan token går ingenting, som förut.
    [Fact]
    public async Task Get_WithoutToken_Returns401()
    {
        var anonymous = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/workplaces/{_shipId}/issues")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/me/workplaces")).StatusCode);
    }

    // Hjälpmetod: byter ut platshållarna i en adress mot klassens id-nummer.
    private string Fill(string path)
    {
        return path
            .Replace("{missing}", MissingId.ToString())
            .Replace("{route}", _routeId.ToString())
            .Replace("{ship}", _shipId.ToString())
            .Replace("{terminal}", _terminalId.ToString());
    }

    // En ögonblicksbild av det som ett skrivande anrop hade kunnat ändra. Två bilder jämförs med Assert.Equal.
    // En "record" jämförs fält för fält, så två bilder är lika bara om alla tal och texter är lika.
    private record Snapshot(int Issues, int Events, int Handovers, int Messages, string IssueLocation, string IssueStatus, int IssueVersion);

    private async Task<Snapshot> SnapshotAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var issue = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == _openShipIssueId);

        return new Snapshot(
            await db.Issues.CountAsync(),
            await db.Set<IssueEvent>().CountAsync(),
            await db.Handovers.CountAsync(),
            await db.PassengerMessages.CountAsync(),
            issue.Location,
            issue.Status.ToString(),
            issue.Version);
    }
}