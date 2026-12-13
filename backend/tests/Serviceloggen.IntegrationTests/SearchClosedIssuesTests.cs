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

// Testar GET /api/issues/search genom hela kedjan: token, controller, IssueService, frågan mot databasen
// och felhanteringen. Testerna bevisar US-3.3 (söka bland stängda problem), KF-4 (minst ett år bakåt)
// och att arkivet följer behörighetsmatrisen (US-5.2, MB-3).
//
// Klassen har en egen rutt, "Testrutt Arkiv", med tre fartyg:
// - "M/S Testarkiv", där sökningarna görs. Konton: 8301 (personal) och 8302 (skiftledare).
// - "M/S Testarkivgranne", som har ett stängt problem i samma hytt. Konto: 8303 (personal).
// - "M/S Testarkivtak", som har 55 stängda problem, för att visa taket på 50. Konto: 8305 (personal).
// 8304 är ruttansvarig för testrutten.
//
// De stängda problemen läggs in direkt i databasen, eftersom API:t alltid stänger "nu"
// och testerna behöver problem som stängdes för 12 dagar, 11 månader och 14 månader sedan.
// Inget test ändrar datan, så testerna kan köras i vilken ordning som helst.
[Collection(ApiCollection.Name)]
public class SearchClosedIssuesTests : IAsyncLifetime
{
    private const string StaffNumber = "8301";
    private const string ShiftLeaderNumber = "8302";
    private const string NeighbourStaffNumber = "8303";
    private const string RouteManagerNumber = "8304";
    private const string LimitStaffNumber = "8305";

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _shipId;
    private int _limitShipId;

    public SearchClosedIssuesTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets rutt, fartyg, konton och problem om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var existingStaff = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == StaffNumber);
        if (existingStaff is not null)
        {
            _shipId = existingStaff.WorkplaceId!.Value;
            _limitShipId = await db.Workplaces.Where(workplace => workplace.Name == "M/S Testarkivtak").Select(workplace => workplace.Id).SingleAsync();
            return;
        }

        var route = new Route("Testrutt Arkiv");
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testarkiv");
        var neighbour = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testarkivgranne");
        var limitShip = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testarkivtak");
        db.Workplaces.AddRange(ship, neighbour, limitShip);
        await db.SaveChangesAsync();

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var passwordHash = hasher.Hash(ApiFactory.TestPassword);
        var staff = new User(StaffNumber, "Testarkiv", UserRole.Staff, ship.Id, passwordHash);
        var shiftLeader = new User(ShiftLeaderNumber, "Testledare Arkiv", UserRole.ShiftLeader, ship.Id, passwordHash);
        var routeManager = new User(RouteManagerNumber, "Testrutt Arkiv", UserRole.RouteManager, workplaceId: null, passwordHash);
        db.Users.AddRange(
            staff,
            shiftLeader,
            routeManager,
            new User(NeighbourStaffNumber, "Testarkivgranne", UserRole.Staff, neighbour.Id, passwordHash),
            new User(LimitStaffNumber, "Testarkivtak", UserRole.Staff, limitShip.Id, passwordHash));
        await db.SaveChangesAsync();

        db.RouteManagers.Add(new RouteManager(route.Id, routeManager.Id));

        var categories = await db.Categories.ToDictionaryAsync(category => category.Name, category => category.Id);
        var now = DateTime.UtcNow;

        // Hjälpfunktion: ett problem som loggades av personalen och stängdes av skiftledaren en timme senare.
        Issue Closed(int workplaceId, string category, string location, DateTime closedAt, IssueStatus status, string comment)
        {
            var issue = new Issue(workplaceId, departureId: null, categories[category], staff.Id, location, "Testbeskrivning.", severity: IssueSeverity.Medium, closedAt.AddHours(-1));
            issue.Close(shiftLeader.Id, status, comment, closedAt);
            return issue;
        }

        db.Issues.AddRange(
            // Tre stängda problem i samma hytt, med olika ålder. Det mellersta är skrivet med små bokstäver och två mellanslag.
            Closed(ship.Id, "Hytt", "Arkivhytt 7312", now.AddDays(-12), IssueStatus.Resolved, "Bytte låscylinder."),
            Closed(ship.Id, "Hytt", "arkivhytt  7312", now.AddMonths(-11), IssueStatus.CannotBeResolvedOnBoard, "Reservdel saknas ombord."),
            Closed(ship.Id, "Hytt", "Arkivhytt 7312", now.AddMonths(-14), IssueStatus.Resolved, "Smorde låset."),
            // Andra platser och kategorier på samma fartyg.
            Closed(ship.Id, "Butik", "Arkivbutik däck 7", now.AddDays(-3), IssueStatus.Resolved, "Kassan byttes."),
            Closed(ship.Id, "Skyltning", "Arkivskylt 50% rabatt", now.AddDays(-4), IssueStatus.Resolved, "Skylten togs ner."),
            Closed(ship.Id, "Skyltning", "Arkivskylt 500 kr", now.AddDays(-5), IssueStatus.Resolved, "Skylten byttes."),
            Closed(ship.Id, "Övrigt", "Arkivtrappa Östra", now.AddDays(-6), IssueStatus.Resolved, "Halkskydd lades på."),
            // Samma hytt, men fortfarande öppet. Det hör inte till arkivet.
            new Issue(ship.Id, departureId: null, categories["Hytt"], staff.Id, "Arkivhytt 7312", "Fortfarande öppet.", severity: IssueSeverity.Medium, now.AddHours(-2)),
            // Samma hytt på grannfartyget. Den ska aldrig synas i sökningar på M/S Testarkiv.
            Closed(neighbour.Id, "Hytt", "Arkivhytt 7312", now.AddDays(-5), IssueStatus.Resolved, "Grannens lagning."));

        // 55 stängda problem på det tredje fartyget, ett per minut bakåt. Nummer 1 är det senast stängda.
        for (var number = 1; number <= 55; number++)
        {
            db.Issues.Add(Closed(limitShip.Id, "Hytt", $"Takhytt {number}", now.AddMinutes(-number), IssueStatus.Resolved, "Lagat."));
        }

        await db.SaveChangesAsync();

        _shipId = ship.Id;
        _limitShipId = limitShip.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // US-3.3, första kriteriet: en sökning på "arkivhytt 7312" ger alla stängda problem på den platsen på min arbetsplats,
    // med status och vad som gjordes. Senast stängda står först. Det öppna problemet och grannfartygets är inte med.
    [Fact]
    public async Task Search_LocationOnOwnWorkplace_ReturnsAllClosedIssuesThereWithStatusAndWhatWasDone()
    {
        var shiftLeader = await _factory.CreateClientForAsync(ShiftLeaderNumber);

        var hits = await SearchAsync(shiftLeader, _shipId, "arkivhytt 7312");

        Assert.Equal(
            new[] { "Bytte låscylinder.", "Reservdel saknas ombord.", "Smorde låset." },
            hits.Select(hit => hit.GetProperty("closingComment").GetString()));

        var newest = hits[0];
        Assert.Equal("Arkivhytt 7312", newest.GetProperty("location").GetString());
        Assert.Equal("Hytt", newest.GetProperty("categoryName").GetString());
        Assert.Equal("Resolved", newest.GetProperty("status").GetString());
        Assert.Equal("Testledare Arkiv", newest.GetProperty("closedByName").GetString());
        Assert.InRange(newest.GetProperty("closedAt").GetDateTime(), DateTime.UtcNow.AddDays(-12).AddMinutes(-5), DateTime.UtcNow.AddDays(-12).AddMinutes(5));
        Assert.True(newest.GetProperty("id").GetInt32() > 0);

        // Det mellersta sparades som "arkivhytt  7312" och visas så, men hittas ändå. Statusen är den andra sortens stängning.
        Assert.Equal("arkivhytt  7312", hits[1].GetProperty("location").GetString());
        Assert.Equal("CannotBeResolvedOnBoard", hits[1].GetProperty("status").GetString());
    }

    // US-3.3, andra kriteriet, och KF-4: med perioden "Senaste året" finns problemet som stängdes för 11 månader sedan med.
    // Det som stängdes för 14 månader sedan är inte med.
    [Fact]
    public async Task Search_PeriodLastYear_IncludesIssueClosedElevenMonthsAgoButNotFourteen()
    {
        var shiftLeader = await _factory.CreateClientForAsync(ShiftLeaderNumber);
        var oneYearAgo = DateTime.UtcNow.AddYears(-1).ToString("O");

        var hits = await SearchAsync(shiftLeader, _shipId, "arkivhytt 7312", oneYearAgo);

        Assert.Equal(
            new[] { "Bytte låscylinder.", "Reservdel saknas ombord." },
            hits.Select(hit => hit.GetProperty("closingComment").GetString()));
    }

    // Perioden "Senaste 30 dagarna", här skickad som ett datum utan klockslag: bara det som stängdes för 12 dagar sedan.
    [Fact]
    public async Task Search_PeriodLastThirtyDaysAsPlainDate_ReturnsOnlyTheRecentOne()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var thirtyDaysAgo = DateTime.UtcNow.AddDays(-30).ToString("yyyy-MM-dd");

        var hits = await SearchAsync(staff, _shipId, "arkivhytt 7312", thirtyDaysAgo);

        Assert.Equal("Bytte låscylinder.", Assert.Single(hits).GetProperty("closingComment").GetString());
    }

    // Sökningen bryr sig inte om stora och små bokstäver, och ett ensamt ord räcker. Det gäller även Ö.
    [Theory]
    [InlineData("ARKIVHYTT", 3)]
    [InlineData("7312", 3)]
    [InlineData("7312 arkivhytt", 3)]
    [InlineData("arkivhytt 73", 3)]
    [InlineData("östra", 1)]
    [InlineData("ARKIVTRAPPA ÖSTRA", 1)]
    public async Task Search_IsCaseInsensitiveAndMatchesEachWordAnywhere(string query, int expectedHits)
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);

        var hits = await SearchAsync(staff, _shipId, query);

        Assert.Equal(expectedHits, hits.Count);
    }

    // Sökordet får också matcha kategorins namn, som prototypen lovar ("Sök på plats eller kategori").
    // Alla ord måste matcha: "skyltning 500" ger bara skylten med 500 i platsen.
    [Fact]
    public async Task Search_WordMayMatchTheCategoryName_AndEveryWordMustMatch()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);

        var byCategory = await SearchAsync(staff, _shipId, "skyltning");
        var byCategoryAndLocation = await SearchAsync(staff, _shipId, "skyltning 500");
        var byUppercaseCategory = await SearchAsync(staff, _shipId, "ÖVRIGT");

        Assert.Equal(2, byCategory.Count);
        Assert.Equal("Arkivskylt 500 kr", Assert.Single(byCategoryAndLocation).GetProperty("location").GetString());
        Assert.Equal("Arkivtrappa Östra", Assert.Single(byUppercaseCategory).GetProperty("location").GetString());
    }

    // Tecknen % och _ betyder "vad som helst" i databasens mönster. I en sökning ska de vara vanliga tecken:
    // "50%" hittar skylten med 50%, inte den med 500, och "_" hittar ingenting.
    [Fact]
    public async Task Search_PercentAndUnderscore_AreOrdinaryCharacters()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);

        var percent = await SearchAsync(staff, _shipId, "50%");
        var underscore = await SearchAsync(staff, _shipId, "arkivskylt_50");

        Assert.Equal("Arkivskylt 50% rabatt", Assert.Single(percent).GetProperty("location").GetString());
        Assert.Empty(underscore);
    }

    // US-3.3, tredje kriteriet (API:ts del): en sökning utan träffar ger 200 och en tom lista, inte ett fel.
    [Fact]
    public async Task Search_NothingMatches_Returns200WithEmptyList()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);

        var response = await staff.GetAsync($"/api/issues/search?workplaceId={_shipId}&q=finnsinte-xyz");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
    }

    // Ett tomt sökfält visar allt som stängdes under perioden, och aldrig något öppet.
    [Fact]
    public async Task Search_EmptyQuery_ReturnsEverythingClosedInThePeriod()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var thirtyDaysAgo = DateTime.UtcNow.AddDays(-30).ToString("O");

        var hits = await SearchAsync(staff, _shipId, query: null, thirtyDaysAgo);

        Assert.Equal(
            new[] { "Arkivbutik däck 7", "Arkivskylt 50% rabatt", "Arkivskylt 500 kr", "Arkivtrappa Östra", "Arkivhytt 7312" },
            hits.Select(hit => hit.GetProperty("location").GetString()));
        Assert.DoesNotContain(hits, hit => hit.GetProperty("closingComment").GetString() == "");
    }

    // Taket: fartyget har 55 stängda problem. Sökningen lämnar de 50 senast stängda, med det allra senaste först.
    [Fact]
    public async Task Search_MoreThanFiftyHits_ReturnsTheFiftyMostRecentlyClosed()
    {
        var staff = await _factory.CreateClientForAsync(LimitStaffNumber);

        var hits = await SearchAsync(staff, _limitShipId, "takhytt");

        Assert.Equal(50, hits.Count);
        Assert.Equal("Takhytt 1", hits[0].GetProperty("location").GetString());
        Assert.Equal("Takhytt 50", hits[49].GetProperty("location").GetString());
    }

    // Behörighetsmatrisen: ruttansvarig söker i arkivet för arbetsplatserna på sin egen rutt.
    [Fact]
    public async Task Search_RouteManagerOnOwnRoute_Returns200WithTheHits()
    {
        var routeManager = await _factory.CreateClientForAsync(RouteManagerNumber);

        var hits = await SearchAsync(routeManager, _shipId, "arkivhytt 7312");

        Assert.Equal(3, hits.Count);
    }

    // US-5.2 och MB-3: den som inte får se arbetsplatsen får 403 och inga träffar. Det gäller personal på grannfartyget
    // (samma rutt) och seed-datans personal, skiftledare och ruttansvarig (andra rutter).
    // Admin stod också här fram till #87 (beslut 92). Admins sökning bevisas i AdminReadAccessTests.
    [Theory]
    [InlineData(NeighbourStaffNumber)]
    [InlineData("1001")]
    [InlineData("1002")]
    [InlineData("3001")]
    public async Task Search_UserWhoMayNotSeeTheWorkplace_Returns403WithoutAnyHits(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.GetAsync($"/api/issues/search?workplaceId={_shipId}&q=arkivhytt");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Arkivhytt", body);
        Assert.DoesNotContain("låscylinder", body);
    }

    // En arbetsplats som inte finns, och ett anrop utan arbetsplats, ger samma 403 med samma text som någon annans
    // arbetsplats. Svaret avslöjar alltså inte vilka arbetsplatser som finns.
    [Theory]
    [InlineData("workplaceId=999999&q=arkivhytt")]
    [InlineData("q=arkivhytt")]
    public async Task Search_WorkplaceMissingOrUnknown_ReturnsSame403AsSomeoneElsesWorkplace(string queryString)
    {
        var neighbour = await _factory.CreateClientForAsync(NeighbourStaffNumber);

        var unknown = await neighbour.GetAsync($"/api/issues/search?{queryString}");
        var notMine = await neighbour.GetAsync($"/api/issues/search?workplaceId={_shipId}&q=arkivhytt");

        Assert.Equal(HttpStatusCode.Forbidden, unknown.StatusCode);
        Assert.Equal(
            (await notMine.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString(),
            (await unknown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
    }

    // Utan token går det inte att söka alls.
    [Fact]
    public async Task Search_WithoutToken_Returns401()
    {
        var anonymous = _factory.CreateClient();

        var response = await anonymous.GetAsync($"/api/issues/search?workplaceId={_shipId}&q=arkivhytt");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // En söktext på mer än 100 tecken ger 400 med ett svenskt meddelande.
    [Fact]
    public async Task Search_QueryLongerThanOneHundredCharacters_Returns400()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);

        var response = await staff.GetAsync($"/api/issues/search?workplaceId={_shipId}&q={new string('a', 101)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Sökningen får vara högst 100 tecken.", problem.GetProperty("detail").GetString());
    }

    // Ett datum som inte går att tolka ger 400, inte ett serverfel.
    [Fact]
    public async Task Search_FromIsNotADate_Returns400()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);

        var response = await staff.GetAsync($"/api/issues/search?workplaceId={_shipId}&from=igår");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Säkerhet: söktexten är ett värde att jämföra mot, aldrig en del av SQL-kommandot. Ett försök att smyga in
    // ett eget kommando ger en vanlig sökning utan träffar, och alla problem finns kvar efteråt.
    [Theory]
    [InlineData("'; DROP TABLE \"Issues\"; --")]
    [InlineData("' OR '1'='1")]
    [InlineData("%' OR 1=1 --")]
    public async Task Search_SqlInTheQuery_IsTreatedAsTextAndChangesNothing(string query)
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var countBefore = await CountIssuesAsync();

        var response = await staff.GetAsync($"/api/issues/search?workplaceId={_shipId}&q={Uri.EscapeDataString(query)}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.Equal(countBefore, await CountIssuesAsync());
    }

    // Hjälpmetod: gör en sökning som ska gå igenom och lämnar tillbaka träffarna som en lista.
    // Uri.EscapeDataString gör om tecken som mellanslag, % och Ö så att de kan stå i en adress.
    private static async Task<List<JsonElement>> SearchAsync(HttpClient client, int workplaceId, string? query, string? from = null)
    {
        var url = $"/api/issues/search?workplaceId={workplaceId}";
        if (query is not null) url += $"&q={Uri.EscapeDataString(query)}";
        if (from is not null) url += $"&from={Uri.EscapeDataString(from)}";

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
    }

    // Hjälpmetod: räknar alla problem i databasen. Skulle tabellen vara borta kastar frågan ett fel, och testet faller.
    private async Task<int> CountIssuesAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.Issues.CountAsync();
    }
}
