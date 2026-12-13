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

// Testar POST /api/issues/{id}/close genom hela kedjan: token, controller, IssueService, regeln i Issue,
// databasen och felhanteringen. Testerna bevisar US-1.6 (stänga ett problem med en kommentar) och
// MB-1 (personal försöker stänga ett problem).
//
// Klassen har en egen rutt, "Testrutt Stäng", med fartyget "M/S Teststäng" och tre konton:
// 7801 (personal), 7802 (skiftledare) och 7803 (ruttansvarig för testrutten).
// Varje test loggar ett eget problem på fartyget. De som ska nekas utifrån är seed-datans konton:
// Anton (1002, skiftledare på M/S Nordvåg), Omar (2001, personal i terminalen) och admin (9001).
[Collection(ApiCollection.Name)]
public class CloseIssueEndpointTests : IAsyncLifetime
{
    private const string TestStaffNumber = "7801";
    private const string TestShiftLeaderNumber = "7802";
    private const string TestRouteManagerNumber = "7803";

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _shipId;
    private int _shiftLeaderId;

    public CloseIssueEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets rutt, fartyg och tre konton om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var existingShiftLeader = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == TestShiftLeaderNumber);
        if (existingShiftLeader is not null)
        {
            _shiftLeaderId = existingShiftLeader.Id;
            _shipId = existingShiftLeader.WorkplaceId!.Value;
            return;
        }

        var route = new Route("Testrutt Stäng");
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Teststäng");
        db.Workplaces.Add(ship);
        await db.SaveChangesAsync();

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var passwordHash = hasher.Hash(ApiFactory.TestPassword);
        var shiftLeader = new User(TestShiftLeaderNumber, "Testledare Stäng", UserRole.ShiftLeader, ship.Id, passwordHash);
        var routeManager = new User(TestRouteManagerNumber, "Testrutt Stäng", UserRole.RouteManager, workplaceId: null, passwordHash);
        db.Users.AddRange(
            new User(TestStaffNumber, "Testpersonal Stäng", UserRole.Staff, ship.Id, passwordHash),
            shiftLeader,
            routeManager);
        await db.SaveChangesAsync();

        // Kopplar den ruttansvariga till testrutten, så att hen får läsa problemen på fartyget.
        db.RouteManagers.Add(new RouteManager(route.Id, routeManager.Id));
        await db.SaveChangesAsync();

        _shipId = ship.Id;
        _shiftLeaderId = shiftLeader.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // US-1.6, första kriteriet: skiftledaren skriver "Bytte låscylinder" och väljer Åtgärdad. Problemet får
    // statusen Åtgärdad, kommentaren sparas i historiken, och problemet arkiveras: det finns kvar men syns
    // inte längre bland de öppna.
    [Fact]
    public async Task CloseIssue_ShiftLeaderAsResolved_Returns204AndIssueIsArchivedWithCommentInHistory()
    {
        var shiftLeader = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        var issueId = await LogIssueAsync("Stänghytt 801");
        var before = DateTime.UtcNow;

        var response = await CloseAsync(shiftLeader, issueId, "Resolved", "  Bytte låscylinder  ", version: 1);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        // Så: problemet har statusen Åtgärdad, och historiken slutar med stängningen.
        var issue = await shiftLeader.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.Equal("Resolved", issue.GetProperty("status").GetString());
        var history = issue.GetProperty("history").EnumerateArray().ToList();
        Assert.Equal(2, history.Count);
        Assert.Equal("Closed", history[1].GetProperty("type").GetString());
        Assert.Equal("Resolved", history[1].GetProperty("toStatus").GetString());
        Assert.Equal("Bytte låscylinder", history[1].GetProperty("comment").GetString());
        Assert.Equal("Testledare Stäng", history[1].GetProperty("userName").GetString());
        Assert.InRange(history[1].GetProperty("at").GetDateTime(), before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));

        // Så: problemet syns inte längre bland de öppna (arkiverat).
        Assert.DoesNotContain(issueId, await GetOpenIssueIdsAsync(shiftLeader));

        // Så: i databasen står vem som stängde och när.
        var saved = await GetSavedAsync(issueId);
        Assert.Equal(_shiftLeaderId, saved.ClosedById);
        Assert.InRange(saved.ClosedAt!.Value, before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
    }

    // US-1.6, andra kriteriet: problemet går inte att lösa ombord. Det arkiveras med den statusen
    // och syns för ruttansvarig.
    [Fact]
    public async Task CloseIssue_ShiftLeaderAsCannotBeResolvedOnBoard_IsArchivedWithThatStatusAndVisibleToRouteManager()
    {
        var shiftLeader = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        var issueId = await LogIssueAsync("Stänghytt 802");

        var response = await CloseAsync(shiftLeader, issueId, "CannotBeResolvedOnBoard", "Reservdel saknas ombord. Beställd till Frederikshavn.", version: 1);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.DoesNotContain(issueId, await GetOpenIssueIdsAsync(shiftLeader));

        // Så: den ruttansvariga för rutten kan läsa problemet, med statusen och vad som gjordes.
        var routeManager = await _factory.CreateClientForAsync(TestRouteManagerNumber);
        var issue = await routeManager.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.Equal("CannotBeResolvedOnBoard", issue.GetProperty("status").GetString());
        var closing = issue.GetProperty("history").EnumerateArray().Last();
        Assert.Equal("CannotBeResolvedOnBoard", closing.GetProperty("toStatus").GetString());
        Assert.Equal("Reservdel saknas ombord. Beställd till Frederikshavn.", closing.GetProperty("comment").GetString());
    }

    // US-1.6, tredje kriteriet: utan kommentar nekas stängningen, och svaret ber om vad som gjordes.
    [Theory]
    [InlineData("""{ "status": "Resolved", "comment": "", "version": 1 }""")]
    [InlineData("""{ "status": "Resolved", "comment": "   ", "version": 1 }""")]
    [InlineData("""{ "status": "Resolved", "version": 1 }""")]
    public async Task CloseIssue_EmptyComment_Returns400AndIssueStaysOpen(string json)
    {
        var shiftLeader = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        var issueId = await LogIssueAsync("Stänghytt 803");

        var response = await PostJsonAsync(shiftLeader, issueId, json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Skriv vad som gjordes innan problemet stängs.", problem.GetProperty("detail").GetString());
        await AssertStillOpenAsync(issueId, expectedEvents: 1);
    }

    // US-1.6, fjärde kriteriet: skiftledaren tittar på problemet (version 1). Under tiden kommenterar personalen.
    // När skiftledaren stänger nekas det med 409. Hen hämtar den senaste versionen, ser kommentaren, och kan då försöka igen.
    [Fact]
    public async Task CloseIssue_SomeoneElseCommentedMeanwhile_Returns409ThenSucceedsWithTheLatestVersion()
    {
        var shiftLeader = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var issueId = await LogIssueAsync("Stänghytt 804");

        // Givet: skiftledaren har hämtat problemet och sett version 1.
        var seen = await shiftLeader.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        var seenVersion = seen.GetProperty("version").GetInt32();
        Assert.Equal(1, seenVersion);

        // Under tiden: personalen kommenterar.
        await staff.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Tekniker är redan här." });

        // När: skiftledaren stänger med versionen hen såg.
        var conflict = await CloseAsync(shiftLeader, issueId, "CannotBeResolvedOnBoard", "Går inte att laga ombord.", seenVersion);

        // Så: 409 med en text som säger vad som har hänt, och problemet är fortfarande öppet.
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var problem = await conflict.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(409, problem.GetProperty("status").GetInt32());
        Assert.Equal("Någon annan har ändrat problemet under tiden. Läs det senaste och försök igen.", problem.GetProperty("detail").GetString());
        await AssertStillOpenAsync(issueId, expectedEvents: 2);

        // Så: den senaste versionen går att hämta, med kommentaren, och med den går det att försöka igen.
        var latest = await shiftLeader.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.Equal(2, latest.GetProperty("version").GetInt32());
        Assert.Equal("Tekniker är redan här.", latest.GetProperty("history").EnumerateArray().Last().GetProperty("comment").GetString());

        var retry = await CloseAsync(shiftLeader, issueId, "Resolved", "Teknikern lagade låset.", latest.GetProperty("version").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
    }

    // Två anrop som stänger samma problem i samma ögonblick: exakt ett går igenom och det andra får 409.
    // Inget av dem får 500, och problemet har en enda stängning i historiken.
    [Fact]
    public async Task CloseIssue_TwoRequestsAtTheSameTime_OneSucceedsAndTheOtherGets409()
    {
        var first = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        var second = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        var issueId = await LogIssueAsync("Stänghytt 805");

        // Task.WhenAll startar båda anropen utan att vänta på det första, och väntar sedan på båda svaren.
        var responses = await Task.WhenAll(
            CloseAsync(first, issueId, "Resolved", "Bytte låscylinder.", version: 1),
            CloseAsync(second, issueId, "CannotBeResolvedOnBoard", "Går inte att laga.", version: 1));

        var statusCodes = responses.Select(response => response.StatusCode).OrderBy(code => code).ToList();
        Assert.Equal(new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict }, statusCodes);

        var saved = await GetSavedAsync(issueId);
        Assert.Equal(2, saved.EventCount);
        Assert.Equal(2, saved.Version);
    }

    // MB-1, första punkten: personal skickar POST /api/issues/{id}/close direkt till API:t.
    // Anropet nekas med 403, och problemet är fortfarande öppet.
    [Fact]
    public async Task CloseIssue_StaffOnOwnWorkplace_Returns403AndIssueIsStillOpen()
    {
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var issueId = await LogIssueAsync("Stänghytt 806");

        var response = await CloseAsync(staff, issueId, "Resolved", "Jag lagade det själv.", version: 1);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertStillOpenAsync(issueId, expectedEvents: 1);
        Assert.Contains(issueId, await GetOpenIssueIdsAsync(staff));
    }

    // Behörighetsmatrisen: bara skiftledaren på problemets arbetsplats stänger. En skiftledare på en annan
    // arbetsplats, personal i terminalen, ruttansvarig för rutten och admin nekas alla, och problemet är öppet.
    [Theory]
    [InlineData("1002")]
    [InlineData("2001")]
    [InlineData(TestRouteManagerNumber)]
    [InlineData("9001")]
    public async Task CloseIssue_AnyoneButTheShiftLeaderOfTheWorkplace_Returns403AndIssueIsStillOpen(string employeeNumber)
    {
        var issueId = await LogIssueAsync("Stänghytt 807");
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await CloseAsync(client, issueId, "Resolved", "Ska inte sparas.", version: 1);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertStillOpenAsync(issueId, expectedEvents: 1);
    }

    // Personal får samma 403, med samma text, för ett problem som inte finns som för ett som finns.
    // Och behörigheten avgörs före allt annat: ett anrop som är fel på alla sätt ger ändå 403 (beslut 38).
    [Fact]
    public async Task CloseIssue_StaffWithMissingIssueOrInvalidRequest_ReturnsTheSame403()
    {
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var issueId = await LogIssueAsync("Stänghytt 808");

        var existing = await CloseAsync(staff, issueId, "Resolved", "Ska inte sparas.", version: 1);
        var missing = await CloseAsync(staff, 999999, "Resolved", "Ska inte sparas.", version: 1);
        var invalid = await PostJsonAsync(staff, issueId, """{ "status": "Open", "comment": "", "version": 99 }""");

        Assert.Equal(HttpStatusCode.Forbidden, existing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, invalid.StatusCode);
        var existingDetail = (await existing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        var missingDetail = (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        Assert.Equal(existingDetail, missingDetail);
    }

    // Utan token går det inte att stänga (401), och problemet är fortfarande öppet.
    [Fact]
    public async Task CloseIssue_WithoutToken_Returns401AndIssueIsStillOpen()
    {
        var issueId = await LogIssueAsync("Stänghytt 809");

        var response = await CloseAsync(_factory.CreateClient(), issueId, "Resolved", "Ska inte sparas.", version: 1);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AssertStillOpenAsync(issueId, expectedEvents: 1);
    }

    // Ett problem stängs bara som Åtgärdad eller Kan inte åtgärdas ombord. "Öppen", en status som inte finns,
    // ingen status alls och ett anrop utan version ger alla 400, och problemet är fortfarande öppet.
    [Theory]
    [InlineData("""{ "status": "Open", "comment": "Bytte låscylinder.", "version": 1 }""")]
    [InlineData("""{ "status": "Deleted", "comment": "Bytte låscylinder.", "version": 1 }""")]
    [InlineData("""{ "comment": "Bytte låscylinder.", "version": 1 }""")]
    [InlineData("""{ "status": "Resolved", "comment": "Bytte låscylinder." }""")]
    public async Task CloseIssue_InvalidStatusOrMissingVersion_Returns400AndIssueStaysOpen(string json)
    {
        var shiftLeader = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        var issueId = await LogIssueAsync("Stänghytt 810");

        var response = await PostJsonAsync(shiftLeader, issueId, json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertStillOpenAsync(issueId, expectedEvents: 1);
    }

    // Vem som stänger och när kommer från token och servern. Fält i anropet som försöker bestämma dem har ingen verkan.
    [Fact]
    public async Task CloseIssue_RequestTriesToSetUserAndTime_UsesTokenAndServerClock()
    {
        var shiftLeader = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        var issueId = await LogIssueAsync("Stänghytt 811");
        var before = DateTime.UtcNow;

        var response = await PostJsonAsync(shiftLeader, issueId,
            """{ "status": "Resolved", "comment": "Bytte låscylinder.", "version": 1, "closedById": 1, "userName": "Någon Annan", "closedAt": "2020-01-01T00:00:00Z" }""");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var saved = await GetSavedAsync(issueId);
        Assert.Equal(_shiftLeaderId, saved.ClosedById);
        Assert.InRange(saved.ClosedAt!.Value, before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
    }

    // Hjälpmetod: loggar ett problem på testfartyget som testets personal och lämnar tillbaka dess id.
    private async Task<int> LogIssueAsync(string location)
    {
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var categories = await staff.GetFromJsonAsync<JsonElement>("/api/categories");
        var categoryId = categories.EnumerateArray().First().GetProperty("id").GetInt32();

        var response = await staff.PostAsJsonAsync($"/api/workplaces/{_shipId}/issues", new
        {
            categoryId,
            severity = "Medium",
            location,
            description = "Testbeskrivning.",
            // Flera tester loggar samma plats, och det här testet handlar inte om dubblettvarningen (US-1.3).
            // Därför svarar hjälpmetoden "Spara ändå" i förväg. Varningen testas i DuplicateIssueTests.
            confirmDuplicate = true
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    // Hjälpmetod: skickar ett anrop för att stänga ett problem.
    private static Task<HttpResponseMessage> CloseAsync(HttpClient client, int issueId, string status, string comment, int version)
    {
        return client.PostAsJsonAsync($"/api/issues/{issueId}/close", new { status, comment, version });
    }

    // Hjälpmetod: skickar en färdig JSON-text, för anrop som saknar fält eller har värden som inte finns.
    private static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, int issueId, string json)
    {
        return client.PostAsync($"/api/issues/{issueId}/close", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));
    }

    // Hjälpmetod: id för de öppna problemen på testfartyget.
    private async Task<List<int>> GetOpenIssueIdsAsync(HttpClient client)
    {
        var list = await client.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_shipId}/issues");
        return list.EnumerateArray().Select(item => item.GetProperty("id").GetInt32()).ToList();
    }

    // Hjälpmetod: läser ett problem direkt ur databasen, med antalet händelser i historiken.
    private async Task<(IssueStatus Status, int? ClosedById, DateTime? ClosedAt, int Version, int EventCount)> GetSavedAsync(int issueId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.Issues
            .Where(issue => issue.Id == issueId)
            .Select(issue => new { issue.Status, issue.ClosedById, issue.ClosedAt, issue.Version, EventCount = issue.Events.Count })
            .SingleAsync();
        return (row.Status, row.ClosedById, row.ClosedAt, row.Version, row.EventCount);
    }

    // Hjälpmetod: kontrollerar i databasen att problemet är öppet, inte har någon stängning och har så många händelser som väntat.
    private async Task AssertStillOpenAsync(int issueId, int expectedEvents)
    {
        var saved = await GetSavedAsync(issueId);
        Assert.Equal(IssueStatus.Open, saved.Status);
        Assert.Null(saved.ClosedById);
        Assert.Null(saved.ClosedAt);
        Assert.Equal(expectedEvents, saved.EventCount);
    }
}
