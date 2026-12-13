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

// Testar PUT /api/issues/{id} genom hela kedjan: token, controller, IssueService, regeln i Issue,
// databasen och felhanteringen. Testerna bevisar US-1.8 (rätta sitt eget problem samma skift) och
// MB-7 (ändra någon annans problem, eller sitt eget i efterhand).
//
// Klassen har en egen rutt, "Testrutt Rätta", med fartyget "M/S Testrätta" och fyra konton:
// 7911 (personal), 7912 (personal, kollegan), 7913 (skiftledare) och 7914 (ruttansvarig för testrutten).
// Fartyget har två skift: ett som pågår nu, och ett som slutade för ett och ett halvt dygn sedan.
// De som ska nekas utifrån är seed-datans konton: Anton (1002, skiftledare på M/S Nordvåg),
// Omar (2001, personal i terminalen) och admin (9001).
[Collection(ApiCollection.Name)]
public class CorrectIssueEndpointTests : IAsyncLifetime
{
    private const string StaffNumber = "7911";
    private const string ColleagueNumber = "7912";
    private const string ShiftLeaderNumber = "7913";
    private const string RouteManagerNumber = "7914";

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _shipId;
    private int _staffId;
    private int _firstCategoryId;
    private int _secondCategoryId;

    public CorrectIssueEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets rutt, fartyg, konton och skift om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var categoryIds = await db.Categories.OrderBy(category => category.Id).Select(category => category.Id).Take(2).ToListAsync();
        _firstCategoryId = categoryIds[0];
        _secondCategoryId = categoryIds[1];

        var existingStaff = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == StaffNumber);
        if (existingStaff is not null)
        {
            _staffId = existingStaff.Id;
            _shipId = existingStaff.WorkplaceId!.Value;
            return;
        }

        var route = new Route("Testrutt Rätta");
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testrätta");
        db.Workplaces.Add(ship);
        await db.SaveChangesAsync();

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var passwordHash = hasher.Hash(ApiFactory.TestPassword);
        var staff = new User(StaffNumber, "Testpersonal Rätta", UserRole.Staff, ship.Id, passwordHash);
        var shiftLeader = new User(ShiftLeaderNumber, "Testledare Rätta", UserRole.ShiftLeader, ship.Id, passwordHash);
        var routeManager = new User(RouteManagerNumber, "Testrutt Rätta", UserRole.RouteManager, workplaceId: null, passwordHash);
        db.Users.AddRange(
            staff,
            new User(ColleagueNumber, "Testkollega Rätta", UserRole.Staff, ship.Id, passwordHash),
            shiftLeader,
            routeManager);
        await db.SaveChangesAsync();

        db.RouteManagers.Add(new RouteManager(route.Id, routeManager.Id));

        // Två skift på fartyget. Det ena pågår nu och räcker gott över hela testkörningen.
        // Det andra slutade för 38 timmar sedan. Mellan dem finns tid då inget skift pågick.
        var now = DateTime.UtcNow;
        db.Shifts.AddRange(
            new Shift(ship.Id, shiftLeader.Id, now.AddHours(-2), now.AddHours(10)),
            new Shift(ship.Id, shiftLeader.Id, now.AddHours(-50), now.AddHours(-38)));
        await db.SaveChangesAsync();

        _shipId = ship.Id;
        _staffId = staff.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // US-1.8, första kriteriet: personalen rättar sitt eget problem under skiftet det loggades i.
    // De nya uppgifterna visas, och historiken visar vem som rättade, när, och vad som stod förut.
    [Fact]
    public async Task CorrectIssue_StaffOwnIssueSameShift_Returns204AndShowsNewValuesWithHistory()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var issueId = await LogIssueAsync(staff, "Rättahytt 7321");

        // Givet: svaret säger att hen får rätta, så att appen kan visa knappen.
        var seen = await staff.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.True(seen.GetProperty("canCorrect").GetBoolean());
        var before = DateTime.UtcNow;

        // När: hen rättar alla fyra fälten.
        var response = await CorrectAsync(staff, issueId, _secondCategoryId, "  Rättahytt 7312  ", "Låset går inte att låsa inifrån.", "High", version: 1);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        // Så: de nya uppgifterna visas, rensade från mellanslag, och versionen har stigit.
        var issue = await staff.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.Equal(_secondCategoryId, issue.GetProperty("categoryId").GetInt32());
        Assert.Equal("Rättahytt 7312", issue.GetProperty("location").GetString());
        Assert.Equal("Låset går inte att låsa inifrån.", issue.GetProperty("description").GetString());
        Assert.Equal("High", issue.GetProperty("severity").GetString());
        Assert.Equal("Open", issue.GetProperty("status").GetString());
        Assert.Equal(2, issue.GetProperty("version").GetInt32());

        // Och: historiken har rättningen, med vem, när och vad som stod förut.
        var history = issue.GetProperty("history").EnumerateArray().ToList();
        Assert.Equal(2, history.Count);
        var correction = history[1];
        Assert.Equal("Corrected", correction.GetProperty("type").GetString());
        Assert.Equal("Testpersonal Rätta", correction.GetProperty("userName").GetString());
        Assert.InRange(correction.GetProperty("at").GetDateTime(), before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
        Assert.Equal(seen.GetProperty("categoryName").GetString(), correction.GetProperty("previousCategoryName").GetString());
        Assert.Equal("Rättahytt 7321", correction.GetProperty("previousLocation").GetString());
        Assert.Equal("Testbeskrivning.", correction.GetProperty("previousDescription").GetString());
        Assert.Equal("Medium", correction.GetProperty("previousSeverity").GetString());

        // Och: händelsen Skapad har inga tidigare värden.
        Assert.Equal(JsonValueKind.Null, history[0].GetProperty("previousLocation").ValueKind);

        // Och: svaret lämnar inte ut id-numret på den som loggade.
        Assert.False(issue.TryGetProperty("createdById", out _));
    }

    // Rättas bara ett fält har bara det fältet ett tidigare värde i historiken.
    [Fact]
    public async Task CorrectIssue_OnlySeverityChanged_HistoryHasOnlyThePreviousSeverity()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var issueId = await LogIssueAsync(staff, "Rättahytt 7330");

        var response = await CorrectAsync(staff, issueId, _firstCategoryId, "Rättahytt 7330", "Testbeskrivning.", "Low", version: 1);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var issue = await staff.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        var correction = issue.GetProperty("history").EnumerateArray().Last();
        Assert.Equal("Medium", correction.GetProperty("previousSeverity").GetString());
        Assert.Equal(JsonValueKind.Null, correction.GetProperty("previousCategoryName").ValueKind);
        Assert.Equal(JsonValueKind.Null, correction.GetProperty("previousLocation").ValueKind);
        Assert.Equal(JsonValueKind.Null, correction.GetProperty("previousDescription").ValueKind);
    }

    // MB-7, första punkten: en kollega på samma fartyg, under samma skift, skickar PUT direkt till API:t.
    // Svaret är 403, och inget har ändrats.
    [Fact]
    public async Task CorrectIssue_ColleaguesIssue_Returns403AndChangesNothing()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var colleague = await _factory.CreateClientForAsync(ColleagueNumber);
        var issueId = await LogIssueAsync(staff, "Rättahytt 7340");

        var response = await CorrectAsync(colleague, issueId, _secondCategoryId, "Något helt annat", "Påhittad text.", "Low", version: 1);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertUntouchedAsync(issueId, "Rättahytt 7340");

        // Och: kollegan får läsa problemet, men svaret säger att hen inte får rätta det.
        var seen = await colleague.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.False(seen.GetProperty("canCorrect").GetBoolean());
    }

    // MB-7, andra punkten: personalen försöker rätta sitt eget problem från ett tidigare skift.
    [Fact]
    public async Task CorrectIssue_OwnIssueFromEarlierShift_Returns403AndChangesNothing()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        // Problemet loggades för 45 timmar sedan, under skiftet som slutade för 38 timmar sedan.
        var issueId = await AddIssueLoggedAtAsync("Rättahytt 7350", DateTime.UtcNow.AddHours(-45));

        var response = await CorrectAsync(staff, issueId, _firstCategoryId, "Rättahytt 7351", "Testbeskrivning.", "Medium", version: 1);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertUntouchedAsync(issueId, "Rättahytt 7350");

        var seen = await staff.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.False(seen.GetProperty("canCorrect").GetBoolean());
    }

    // UC-9: ett problem som loggades när inget skift pågick kan personalen inte rätta.
    [Fact]
    public async Task CorrectIssue_OwnIssueLoggedOutsideAnyShift_Returns403()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        // För 30 timmar sedan pågick inget av fartygets två skift.
        var issueId = await AddIssueLoggedAtAsync("Rättahytt 7355", DateTime.UtcNow.AddHours(-30));

        var response = await CorrectAsync(staff, issueId, _firstCategoryId, "Rättahytt 7356", "Testbeskrivning.", "Medium", version: 1);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertUntouchedAsync(issueId, "Rättahytt 7355");
    }

    // US-1.8, andra kriteriet: skiftledaren rättar ett öppet problem som någon annan loggade under ett tidigare skift.
    [Fact]
    public async Task CorrectIssue_ShiftLeaderOthersIssueFromEarlierShift_Returns204()
    {
        var shiftLeader = await _factory.CreateClientForAsync(ShiftLeaderNumber);
        var issueId = await AddIssueLoggedAtAsync("Rättahytt 7360", DateTime.UtcNow.AddHours(-45));

        var seen = await shiftLeader.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.True(seen.GetProperty("canCorrect").GetBoolean());

        var response = await CorrectAsync(shiftLeader, issueId, _firstCategoryId, "Rättahytt 7361", "Testbeskrivning.", "Medium", version: 1);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var issue = await shiftLeader.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.Equal("Rättahytt 7361", issue.GetProperty("location").GetString());
        var correction = issue.GetProperty("history").EnumerateArray().Last();
        Assert.Equal("Testledare Rätta", correction.GetProperty("userName").GetString());
        Assert.Equal("Rättahytt 7360", correction.GetProperty("previousLocation").GetString());
    }

    // MB-7, tredje punkten: ett stängt problem kan inte rättas, inte heller av skiftledaren.
    // Anropet har rätt version, så det är regeln om stängda problem som säger nej.
    [Fact]
    public async Task CorrectIssue_ClosedIssueByShiftLeader_Returns400AndChangesNothing()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var shiftLeader = await _factory.CreateClientForAsync(ShiftLeaderNumber);
        var issueId = await LogIssueAsync(staff, "Rättahytt 7370");
        var closed = await shiftLeader.PostAsJsonAsync($"/api/issues/{issueId}/close", new { status = "Resolved", comment = "Bytte låscylinder.", version = 1 });
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);

        var response = await CorrectAsync(shiftLeader, issueId, _secondCategoryId, "Något helt annat", "Påhittad text.", "Low", version: 2);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("stängt", problem.GetProperty("detail").GetString());

        // Så: platsen är densamma, historiken har bara Skapad och Stängd, och ingen får rätta.
        var issue = await shiftLeader.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.Equal("Rättahytt 7370", issue.GetProperty("location").GetString());
        Assert.Equal("Resolved", issue.GetProperty("status").GetString());
        Assert.Equal(new[] { "Created", "Closed" }, issue.GetProperty("history").EnumerateArray().Select(item => item.GetProperty("type").GetString()));
        Assert.False(issue.GetProperty("canCorrect").GetBoolean());

        // Och: inte heller den som loggade, under samma skift, får rätta det stängda problemet.
        var byStaff = await CorrectAsync(staff, issueId, _firstCategoryId, "Rättahytt 7371", "Testbeskrivning.", "Medium", version: 2);
        Assert.Equal(HttpStatusCode.BadRequest, byStaff.StatusCode);
    }

    // MB-7, fjärde punkten: en annan arbetsplats, ruttansvarig och admin nekas med 403.
    // Den ruttansvariga ansvarar för just den här rutten och får läsa problemet, men inte rätta det.
    [Theory]
    [InlineData("1002")]
    [InlineData("2001")]
    [InlineData(RouteManagerNumber)]
    [InlineData("9001")]
    public async Task CorrectIssue_OtherWorkplaceRouteManagerOrAdmin_Returns403AndChangesNothing(string employeeNumber)
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var outsider = await _factory.CreateClientForAsync(employeeNumber);
        var issueId = await LogIssueAsync(staff, $"Rättahytt 738{employeeNumber[0]}");

        var response = await CorrectAsync(outsider, issueId, _secondCategoryId, "Något helt annat", "Påhittad text.", "Low", version: 1);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertUntouchedAsync(issueId, $"Rättahytt 738{employeeNumber[0]}");
    }

    // Den ruttansvariga får läsa problemet, och svaret säger att hen inte får rätta det.
    [Fact]
    public async Task GetIssue_RouteManager_CanCorrectIsFalse()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var routeManager = await _factory.CreateClientForAsync(RouteManagerNumber);
        var issueId = await LogIssueAsync(staff, "Rättahytt 7389");

        var seen = await routeManager.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");

        Assert.False(seen.GetProperty("canCorrect").GetBoolean());
    }

    // Utan token svarar API:t 401, och ett problem som inte finns ger samma 403 som ett man inte får rätta (MB-3).
    [Fact]
    public async Task CorrectIssue_WithoutTokenOrUnknownIssue_Returns401And403()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var issueId = await LogIssueAsync(staff, "Rättahytt 7390");

        var anonymous = await CorrectAsync(_factory.CreateClient(), issueId, _firstCategoryId, "Rättahytt 7391", "Testbeskrivning.", "Medium", version: 1);
        var unknown = await CorrectAsync(staff, int.MaxValue, _firstCategoryId, "Rättahytt 7391", "Testbeskrivning.", "Medium", version: 1);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, unknown.StatusCode);
        await AssertUntouchedAsync(issueId, "Rättahytt 7390");
    }

    // US-1.8, fjärde kriteriet: töms alla fyra fälten sparas inget, och svaret säger vilka fält som saknas.
    [Fact]
    public async Task CorrectIssue_AllFieldsEmptied_Returns400WithAnErrorPerFieldAndChangesNothing()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var issueId = await LogIssueAsync(staff, "Rättahytt 7400");

        var response = await PutJsonAsync(staff, issueId, """{ "categoryId": null, "location": "  ", "description": "", "severity": null, "version": 1 }""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.Equal(new[] { "categoryId", "description", "location", "severity" }, errors.EnumerateObject().Select(field => field.Name).OrderBy(name => name));
        await AssertUntouchedAsync(issueId, "Rättahytt 7400");
    }

    // En kategori som inte finns, och en svårighetsgrad som inte är någon nivå, nekas med 400.
    [Theory]
    [InlineData("""{ "categoryId": 987654, "location": "Rättahytt 7411", "description": "Text.", "severity": "Low", "version": 1 }""")]
    [InlineData("""{ "categoryId": 1, "location": "Rättahytt 7411", "description": "Text.", "severity": "Kritisk", "version": 1 }""")]
    [InlineData("""{ "categoryId": 1, "location": "Rättahytt 7411", "description": "Text.", "severity": 7, "version": 1 }""")]
    [InlineData("""{ "categoryId": 1, "location": "Rättahytt 7411", "description": "Text.", "severity": "Low" }""")]
    public async Task CorrectIssue_InvalidValues_Returns400AndChangesNothing(string json)
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var issueId = await LogIssueAsync(staff, "Rättahytt 7410");

        var response = await PutJsonAsync(staff, issueId, json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertUntouchedAsync(issueId, "Rättahytt 7410");
    }

    // UC-9, flöde 4c: personalen tittar på problemet (version 1). Under tiden kommenterar skiftledaren.
    // Rättningen nekas med 409. Med den senaste versionen går den igenom.
    [Fact]
    public async Task CorrectIssue_SomeoneElseCommentedMeanwhile_Returns409ThenSucceedsWithTheLatestVersion()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var shiftLeader = await _factory.CreateClientForAsync(ShiftLeaderNumber);
        var issueId = await LogIssueAsync(staff, "Rättahytt 7420");
        await shiftLeader.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Tekniker är redan här." });

        var conflict = await CorrectAsync(staff, issueId, _firstCategoryId, "Rättahytt 7421", "Testbeskrivning.", "Medium", version: 1);

        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var latest = await staff.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.Equal("Rättahytt 7420", latest.GetProperty("location").GetString());

        var retry = await CorrectAsync(staff, issueId, _firstCategoryId, "Rättahytt 7421", "Testbeskrivning.", "Medium", latest.GetProperty("version").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
    }

    // UC-9, flöde 4a: sparar användaren utan att ha ändrat något svarar API:t 204, men historiken får ingen rad
    // och versionen är densamma.
    [Fact]
    public async Task CorrectIssue_NothingChanged_Returns204AndAddsNoEvent()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var issueId = await LogIssueAsync(staff, "Rättahytt 7430");

        var response = await CorrectAsync(staff, issueId, _firstCategoryId, "Rättahytt 7430", "Testbeskrivning.", "Medium", version: 1);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await AssertUntouchedAsync(issueId, "Rättahytt 7430");
    }

    // US-1.8, tredje kriteriet: rättas platsen räknas det om ifall problemet är återkommande.
    // Problemet loggas med fel hyttnummer och är inte återkommande. Rätt hytt har haft felet förut,
    // så efter rättningen är det återkommande. Rättas det tillbaka försvinner märket igen.
    [Fact]
    public async Task CorrectIssue_LocationCorrected_RecalculatesRecurring()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        await AddIssueLoggedAtAsync("Rättahytt 7440", DateTime.UtcNow.AddDays(-3));
        var issueId = await LogIssueAsync(staff, "Rättahytt 7441");
        Assert.False((await staff.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}")).GetProperty("isRecurring").GetBoolean());

        // När: platsen rättas till hytten som har haft felet förut, skriven med små bokstäver och extra mellanslag.
        var toRightCabin = await CorrectAsync(staff, issueId, _firstCategoryId, "rättahytt  7440", "Testbeskrivning.", "Medium", version: 1);

        Assert.Equal(HttpStatusCode.NoContent, toRightCabin.StatusCode);
        var corrected = await staff.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.True(corrected.GetProperty("isRecurring").GetBoolean());
        Assert.Equal(2, corrected.GetProperty("timesLogged").GetInt32());

        // När: platsen rättas tillbaka. Då finns inget tidigare problem på den platsen.
        var back = await CorrectAsync(staff, issueId, _firstCategoryId, "Rättahytt 7441", "Testbeskrivning.", "Medium", version: 2);

        Assert.Equal(HttpStatusCode.NoContent, back.StatusCode);
        Assert.False((await staff.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}")).GetProperty("isRecurring").GetBoolean());
    }

    // Problemet hittar inte sig självt: rättas bara skrivsättet på platsen blir det inte återkommande.
    [Fact]
    public async Task CorrectIssue_OnlySpellingOfLocationChanged_DoesNotBecomeRecurring()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var issueId = await LogIssueAsync(staff, "rättahytt 7450");

        var response = await CorrectAsync(staff, issueId, _firstCategoryId, "Rättahytt 7450", "Testbeskrivning.", "Medium", version: 1);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var issue = await staff.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.Equal("Rättahytt 7450", issue.GetProperty("location").GetString());
        Assert.False(issue.GetProperty("isRecurring").GetBoolean());
    }

    // Hjälpmetod: loggar ett problem på testfartyget genom API:t, i den första kategorin med svårighetsgraden Medel.
    // Det loggas nu, alltså under skiftet som pågår.
    private async Task<int> LogIssueAsync(HttpClient client, string location)
    {
        var response = await client.PostAsJsonAsync($"/api/workplaces/{_shipId}/issues", new
        {
            categoryId = _firstCategoryId,
            severity = "Medium",
            location,
            description = "Testbeskrivning.",
            confirmDuplicate = true
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    // Hjälpmetod: lägger in ett problem direkt i databasen, loggat av testets personal vid en vald tidpunkt.
    // API:t sätter alltid tiden till nu, så ett problem från ett tidigare skift går bara att skapa så här.
    private async Task<int> AddIssueLoggedAtAsync(string location, DateTime loggedAt)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var issue = new Issue(_shipId, departureId: null, _firstCategoryId, _staffId, location, "Testbeskrivning.", IssueSeverity.Medium, loggedAt);
        db.Issues.Add(issue);
        await db.SaveChangesAsync();
        return issue.Id;
    }

    // Hjälpmetod: skickar en rättning.
    private static Task<HttpResponseMessage> CorrectAsync(HttpClient client, int issueId, int categoryId, string location, string description, string severity, int version)
    {
        return client.PutAsJsonAsync($"/api/issues/{issueId}", new { categoryId, location, description, severity, version });
    }

    // Hjälpmetod: skickar en färdig JSON-text, för anrop som saknar fält eller har värden som inte finns.
    private static Task<HttpResponseMessage> PutJsonAsync(HttpClient client, int issueId, string json)
    {
        return client.PutAsync($"/api/issues/{issueId}", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));
    }

    // Hjälpmetod: kontrollerar direkt i databasen att problemet är som när det loggades:
    // samma plats, kategori, svårighetsgrad och beskrivning, version 1 och bara händelsen Skapad.
    private async Task AssertUntouchedAsync(int issueId, string location)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var saved = await db.Issues.Include(issue => issue.Events).SingleAsync(issue => issue.Id == issueId);

        Assert.Equal(location, saved.Location);
        Assert.Equal(_firstCategoryId, saved.CategoryId);
        Assert.Equal(IssueSeverity.Medium, saved.Severity);
        Assert.Equal("Testbeskrivning.", saved.Description);
        Assert.Equal(IssueStatus.Open, saved.Status);
        Assert.Equal(1, saved.Version);
        Assert.Equal(IssueEventType.Created, Assert.Single(saved.Events).Type);
    }
}
