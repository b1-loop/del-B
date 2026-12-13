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

// Testar GET /api/routes/{id}/patterns genom hela kedjan: token, controller, PatternService och frågorna mot databasen.
// Testerna bevisar US-3.2 (antal per kategori, och de fem vanligaste återkommande problemen per arbetsplats, S4)
// och att mönstervyn följer behörighetsmatrisen (MB-3).
//
// Klassen har två egna rutter:
// - "Testrutt Mönster" med fartyget "M/S Testmönster" och terminalen "Terminal Testmönster".
//   Konton: 8401 (ruttansvarig), 8403 (personal på fartyget) och 8404 (skiftledare på fartyget).
// - "Testrutt Mönstergranne" med fartyget "M/S Testmönstergranne". Konto: 8402 (ruttansvarig).
//
// Problemen läggs in direkt i databasen, eftersom API:t alltid loggar "nu" och testerna behöver problem
// som är 5, 45 och 60 dagar gamla. Inget test ändrar datan, så testerna kan köras i vilken ordning som helst.
//
// Det som finns på "Testrutt Mönster":
//   Fartyget, senaste 30 dagarna: Hytt "Mönsterhytt 1" tre gånger (en med annan stavning) och Wifi "Mönsterlounge" en gång.
//   Fartyget, äldre: Hytt "Mönsterhytt 2" för 45 dagar sedan och Hytt "Mönsterhytt 1" för 60 dagar sedan.
//   Terminalen, senaste 30 dagarna: Skyltning "Mönstergate B" två gånger och Toalett "Mönstertoalett" en gång.
// Grannrutten har "Mönsterhytt 1" två gånger. De ska aldrig synas i svaren för "Testrutt Mönster".
[Collection(ApiCollection.Name)]
public class RoutePatternsTests : IAsyncLifetime
{
    private const string RouteManagerNumber = "8401";
    private const string NeighbourRouteManagerNumber = "8402";
    private const string StaffNumber = "8403";
    private const string ShiftLeaderNumber = "8404";

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _routeId;
    private int _shipId;
    private int _terminalId;
    private int _neighbourShipId;

    public RoutePatternsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets rutter, arbetsplatser, konton och problem om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var existingRoute = await db.Routes.SingleOrDefaultAsync(r => r.Name == "Testrutt Mönster");
        if (existingRoute is not null)
        {
            _routeId = existingRoute.Id;
            _shipId = await WorkplaceIdAsync(db, "M/S Testmönster");
            _terminalId = await WorkplaceIdAsync(db, "Terminal Testmönster");
            _neighbourShipId = await WorkplaceIdAsync(db, "M/S Testmönstergranne");
            return;
        }

        var route = new Route("Testrutt Mönster");
        var neighbourRoute = new Route("Testrutt Mönstergranne");
        db.Routes.AddRange(route, neighbourRoute);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testmönster");
        var terminal = new Workplace(route.Id, WorkplaceType.Terminal, "Terminal Testmönster");
        var neighbourShip = new Workplace(neighbourRoute.Id, WorkplaceType.Ship, "M/S Testmönstergranne");
        db.Workplaces.AddRange(ship, terminal, neighbourShip);
        await db.SaveChangesAsync();

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var passwordHash = hasher.Hash(ApiFactory.TestPassword);
        var routeManager = new User(RouteManagerNumber, "Testmönster Ruttansvarig", UserRole.RouteManager, workplaceId: null, passwordHash);
        var neighbourRouteManager = new User(NeighbourRouteManagerNumber, "Testmönster Granne", UserRole.RouteManager, workplaceId: null, passwordHash);
        var staff = new User(StaffNumber, "Testmönster Personal", UserRole.Staff, ship.Id, passwordHash);
        db.Users.AddRange(
            routeManager,
            neighbourRouteManager,
            staff,
            new User(ShiftLeaderNumber, "Testmönster Skiftledare", UserRole.ShiftLeader, ship.Id, passwordHash));
        await db.SaveChangesAsync();

        db.RouteManagers.AddRange(
            new RouteManager(route.Id, routeManager.Id),
            new RouteManager(neighbourRoute.Id, neighbourRouteManager.Id));

        var categories = await db.Categories.ToDictionaryAsync(category => category.Name, category => category.Id);
        var now = DateTime.UtcNow;

        // Hjälpfunktion: ett problem som loggades för ett visst antal dagar sedan.
        Issue Logged(int workplaceId, string category, string location, int daysAgo)
        {
            return new Issue(workplaceId, departureId: null, categories[category], staff.Id, location, "Testbeskrivning.", severity: IssueSeverity.Medium, now.AddDays(-daysAgo));
        }

        // Ett av problemen stängs, för att visa att mönstren räknar både öppna och stängda.
        var closedCabin = Logged(ship.Id, "Hytt", "Mönsterhytt 1", daysAgo: 20);
        closedCabin.Close(staff.Id, IssueStatus.Resolved, "Lagades.", now.AddDays(-19));

        db.Issues.AddRange(
            closedCabin,
            Logged(ship.Id, "Hytt", "mönsterhytt  1", daysAgo: 10),
            Logged(ship.Id, "Hytt", "Mönsterhytt 1", daysAgo: 5),
            Logged(ship.Id, "Wifi", "Mönsterlounge", daysAgo: 3),
            Logged(ship.Id, "Hytt", "Mönsterhytt 2", daysAgo: 45),
            Logged(ship.Id, "Hytt", "Mönsterhytt 1", daysAgo: 60),
            Logged(terminal.Id, "Skyltning", "Mönstergate B", daysAgo: 8),
            Logged(terminal.Id, "Skyltning", "Mönstergate B", daysAgo: 2),
            Logged(terminal.Id, "Toalett", "Mönstertoalett", daysAgo: 4),
            Logged(neighbourShip.Id, "Hytt", "Mönsterhytt 1", daysAgo: 2),
            Logged(neighbourShip.Id, "Hytt", "Mönsterhytt 1", daysAgo: 1));
        await db.SaveChangesAsync();

        _routeId = route.Id;
        _shipId = ship.Id;
        _terminalId = terminal.Id;
        _neighbourShipId = neighbourShip.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // US-3.2, första, tredje och fjärde kriteriet: ruttansvarig öppnar mönstervyn för sin rutt med de senaste 30 dagarna
    // och ser antal problem per kategori, och en egen lista för fartyget och en för terminalen.
    // Grannruttens problem är inte med, fast grannfartyget har samma hyttnamn.
    [Fact]
    public async Task GetPatterns_RouteManagerLastThirtyDays_ReturnsCountsPerCategoryAndOneListPerWorkplace()
    {
        var routeManager = await _factory.CreateClientForAsync(RouteManagerNumber);

        var patterns = await GetAsync(routeManager, _routeId, DaysAgo(30));

        Assert.Equal("Testrutt Mönster", patterns.GetProperty("routeName").GetString());
        Assert.Equal(7, patterns.GetProperty("totalIssues").GetInt32());
        Assert.Equal(new[] { "Hytt:3", "Skyltning:2", "Toalett:1", "Wifi:1" }, PerCategory(patterns));
        Assert.Equal(
            new[] { "M/S Testmönster | Mönsterhytt 1 (Hytt): 3", "Terminal Testmönster | Mönstergate B (Skyltning): 2" },
            RecurringPerWorkplace(patterns));

        // Varje lista har också arbetsplatsens id, som appen behöver för länken till arkivet.
        Assert.Equal(
            new[] { _shipId, _terminalId },
            patterns.GetProperty("recurringPerWorkplace").EnumerateArray().Select(workplace => workplace.GetProperty("workplaceId").GetInt32()));

        // Det gamla fältet med en gemensam lista för rutten finns inte kvar.
        Assert.False(patterns.TryGetProperty("mostRecurring", out _));

        // Arbetsplatserna till filtret: ruttens två, fartyget först. Grannruttens fartyg är inte med.
        Assert.Equal(
            new[] { "M/S Testmönster", "Terminal Testmönster" },
            patterns.GetProperty("workplaces").EnumerateArray().Select(workplace => workplace.GetProperty("name").GetString()));
    }

    // US-3.2, femte kriteriet: med terminalen vald syns bara terminalens lista och terminalens antal per kategori.
    // Listan över arbetsplatser till filtret är ändå hela ruttens.
    [Fact]
    public async Task GetPatterns_WithTerminalSelected_ReturnsOnlyTheTerminalsIssues()
    {
        var routeManager = await _factory.CreateClientForAsync(RouteManagerNumber);

        var patterns = await GetAsync(routeManager, _routeId, DaysAgo(30), _terminalId);

        Assert.Equal(3, patterns.GetProperty("totalIssues").GetInt32());
        Assert.Equal(new[] { "Skyltning:2", "Toalett:1" }, PerCategory(patterns));
        Assert.Equal(new[] { "Terminal Testmönster | Mönstergate B (Skyltning): 2" }, RecurringPerWorkplace(patterns));
        Assert.Equal(2, patterns.GetProperty("workplaces").GetArrayLength());
    }

    // US-3.2, sjätte kriteriet (API:ts del): en period utan problem ger 200 med nollor och tomma listor, inte ett fel.
    // Båda arbetsplatserna finns ändå med, var och en med en tom lista.
    // Ruttens namn och arbetsplatser finns kvar, så att vyn kan rita rubriken och filtret och föreslå en längre period.
    [Fact]
    public async Task GetPatterns_PeriodWithoutIssues_Returns200WithEmptyLists()
    {
        var routeManager = await _factory.CreateClientForAsync(RouteManagerNumber);

        var patterns = await GetAsync(routeManager, _routeId, DateTime.UtcNow.AddHours(-1).ToString("O"));

        Assert.Equal(0, patterns.GetProperty("totalIssues").GetInt32());
        Assert.Empty(PerCategory(patterns));
        Assert.Equal(new[] { "M/S Testmönster | (inga)", "Terminal Testmönster | (inga)" }, RecurringPerWorkplace(patterns));
        Assert.Equal("Testrutt Mönster", patterns.GetProperty("routeName").GetString());
        Assert.Equal(2, patterns.GetProperty("workplaces").GetArrayLength());
    }

    // US-3.2, andra kriteriet, och skälet till rättningen (S4): ett fartyg med sju återkommande platser visar bara
    // de fem vanligaste. Ett annat fartyg på samma rutt har inga och får en tom lista. Terminalens enda återkommande
    // plats står kvar i terminalens lista, fast fartygets alla sju har loggats minst lika ofta.
    // Testet har en egen rutt, eftersom de andra testerna i klassen räknar på en fast uppsättning problem.
    [Fact]
    public async Task GetPatterns_ShipWithMoreThanFive_ShowsItsTopFiveAndOtherWorkplacesKeepTheirOwnLists()
    {
        int routeId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var route = new Route($"Testrutt Topp {Guid.NewGuid():N}");
            db.Routes.Add(route);
            await db.SaveChangesAsync();

            var busyShip = new Workplace(route.Id, WorkplaceType.Ship, "M/S Topp A");
            var quietShip = new Workplace(route.Id, WorkplaceType.Ship, "M/S Topp B");
            var terminal = new Workplace(route.Id, WorkplaceType.Terminal, "Terminal Topp");
            db.Workplaces.AddRange(busyShip, quietShip, terminal);
            await db.SaveChangesAsync();

            // Klassens ruttansvariga får ansvar för den här rutten också.
            var routeManagerId = await db.Users.Where(user => user.EmployeeNumber == RouteManagerNumber).Select(user => user.Id).SingleAsync();
            db.RouteManagers.Add(new RouteManager(route.Id, routeManagerId));

            var cabinId = await db.Categories.Where(category => category.Name == "Hytt").Select(category => category.Id).SingleAsync();
            var now = DateTime.UtcNow;
            var minutes = 0;

            // Hjälpfunktion: lägger in samma plats ett antal gånger, med en minut mellan varje.
            void Log(Workplace workplace, string location, int times)
            {
                for (var i = 0; i < times; i++)
                {
                    db.Issues.Add(new Issue(workplace.Id, departureId: null, cabinId, routeManagerId, location, "Testbeskrivning.", IssueSeverity.Medium, now.AddDays(-2).AddMinutes(minutes++)));
                }
            }

            // Fartyg A: sju platser. Hytt 7 fyra gånger, hytt 6 tre gånger och hytt 1 till 5 två gånger var.
            for (var number = 1; number <= 5; number++)
            {
                Log(busyShip, $"Topphytt {number}", times: 2);
            }

            Log(busyShip, "Topphytt 6", times: 3);
            Log(busyShip, "Topphytt 7", times: 4);

            // Fartyg B: ett enda problem. Det är inte återkommande.
            Log(quietShip, "Topphytt 1", times: 1);

            // Terminalen: en plats två gånger.
            Log(terminal, "Toppvilrum", times: 2);
            await db.SaveChangesAsync();
            routeId = route.Id;
        }

        var routeManager = await _factory.CreateClientForAsync(RouteManagerNumber);

        var patterns = await GetAsync(routeManager, routeId, DaysAgo(30));

        Assert.Equal(20, patterns.GetProperty("totalIssues").GetInt32());
        Assert.Equal(
            new[]
            {
                "M/S Topp A | Topphytt 7 (Hytt): 4",
                "M/S Topp A | Topphytt 6 (Hytt): 3",
                "M/S Topp A | Topphytt 1 (Hytt): 2",
                "M/S Topp A | Topphytt 2 (Hytt): 2",
                "M/S Topp A | Topphytt 3 (Hytt): 2",
                "M/S Topp B | (inga)",
                "Terminal Topp | Toppvilrum (Hytt): 2",
            },
            RecurringPerWorkplace(patterns));
    }

    // En längre period tar med de äldre problemen: 90 dagar ger nio problem, och "Mönsterhytt 1" har då loggats fyra gånger.
    // Utan "from" finns ingen gräns bakåt, och svaret blir detsamma här. Datumet får också skickas utan klockslag.
    [Theory]
    [InlineData(90, false)]
    [InlineData(90, true)]
    [InlineData(null, false)]
    public async Task GetPatterns_LongerOrNoPeriod_IncludesOlderIssues(int? days, bool plainDate)
    {
        var routeManager = await _factory.CreateClientForAsync(RouteManagerNumber);
        var from = days is null ? null : plainDate ? DateTime.UtcNow.AddDays(-days.Value).ToString("yyyy-MM-dd") : DaysAgo(days.Value);

        var patterns = await GetAsync(routeManager, _routeId, from);

        Assert.Equal(9, patterns.GetProperty("totalIssues").GetInt32());
        Assert.Equal("Hytt:5", PerCategory(patterns)[0]);
        Assert.Equal("M/S Testmönster | Mönsterhytt 1 (Hytt): 4", RecurringPerWorkplace(patterns)[0]);
    }

    // Behörighetsmatrisen och MB-3: bara ruttens egen ruttansvariga får se mönstren. Nekas gör grannruttens ruttansvariga,
    // seed-datans ruttansvariga, och personal och skiftledare på ruttens eget fartyg. Svaret innehåller inga problem.
    // Admin stod också här fram till #87 (beslut 92). Admins läsning bevisas i AdminReadAccessTests.
    [Theory]
    [InlineData(NeighbourRouteManagerNumber)]
    [InlineData("3001")]
    [InlineData(StaffNumber)]
    [InlineData(ShiftLeaderNumber)]
    public async Task GetPatterns_UserWhoIsNotRouteManagerOfTheRoute_Returns403WithoutAnyData(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.GetAsync($"/api/routes/{_routeId}/patterns");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Mönsterhytt", body);
        Assert.DoesNotContain("Testmönster", body);
    }

    // MB-3: ruttansvarig byter id i adressen. En rutt som inte finns, en arbetsplats på grannrutten och en arbetsplats
    // som inte finns ger alla samma 403 med samma text som grannens rutt. Svaret avslöjar alltså inte vad som finns.
    [Fact]
    public async Task GetPatterns_UnknownRouteOrWorkplaceOutsideTheRoute_ReturnsSame403AsSomeoneElsesRoute()
    {
        var routeManager = await _factory.CreateClientForAsync(RouteManagerNumber);
        var neighbourRouteId = await NeighbourRouteIdAsync();

        var notMine = await routeManager.GetAsync($"/api/routes/{neighbourRouteId}/patterns");
        var unknownRoute = await routeManager.GetAsync("/api/routes/999999/patterns");
        var neighbourWorkplace = await routeManager.GetAsync($"/api/routes/{_routeId}/patterns?workplaceId={_neighbourShipId}");
        var unknownWorkplace = await routeManager.GetAsync($"/api/routes/{_routeId}/patterns?workplaceId=999999");

        // Ett svar kan bara läsas en gång, så varje svars text läses ut här och jämförs sedan.
        var details = new List<string?>();
        foreach (var response in new[] { notMine, unknownRoute, neighbourWorkplace, unknownWorkplace })
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            details.Add(await DetailAsync(response));
        }

        // Alla fyra texterna är lika med den första, alltså den för grannens rutt.
        Assert.NotNull(details[0]);
        Assert.All(details, detail => Assert.Equal(details[0], detail));
    }

    // Utan token går det inte att se några mönster.
    [Fact]
    public async Task GetPatterns_WithoutToken_Returns401()
    {
        var anonymous = _factory.CreateClient();

        var response = await anonymous.GetAsync($"/api/routes/{_routeId}/patterns");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Ett datum som inte går att tolka ger 400, inte ett serverfel.
    [Fact]
    public async Task GetPatterns_FromIsNotADate_Returns400()
    {
        var routeManager = await _factory.CreateClientForAsync(RouteManagerNumber);

        var response = await routeManager.GetAsync($"/api/routes/{_routeId}/patterns?from=igår");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Ruttansvarigs lista över arbetsplatser talar nu om vilken rutt varje arbetsplats ligger på, med ruttens id.
    // Det är så appen vet vilken rutts mönstervy den ska öppna.
    [Fact]
    public async Task GetManagedWorkplaces_IncludesTheRouteIdOfEachWorkplace()
    {
        var routeManager = await _factory.CreateClientForAsync(RouteManagerNumber);

        var workplaces = (await routeManager.GetFromJsonAsync<JsonElement>("/api/me/workplaces")).EnumerateArray().ToList();

        Assert.Equal(2, workplaces.Count);
        Assert.All(workplaces, workplace => Assert.Equal(_routeId, workplace.GetProperty("routeId").GetInt32()));
    }

    // Hjälpmetod: hämtar mönstren i ett anrop som ska gå igenom.
    private static async Task<JsonElement> GetAsync(HttpClient client, int routeId, string? from, int? workplaceId = null)
    {
        var parts = new List<string>();
        if (from is not null) parts.Add($"from={Uri.EscapeDataString(from)}");
        if (workplaceId is not null) parts.Add($"workplaceId={workplaceId}");

        var response = await client.GetAsync($"/api/routes/{routeId}/patterns?{string.Join("&", parts)}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    // Hjälpmetod: en tidpunkt för ett antal dagar sedan, som text i UTC. En minuts marginal,
    // så att ett problem som loggades för exakt så många dagar sedan säkert räknas som utanför.
    private static string DaysAgo(int days) => DateTime.UtcNow.AddDays(-days).AddMinutes(1).ToString("O");

    // Hjälpmetod: "Per kategori" som korta texter, t.ex. "Hytt:3", så att ett test kan jämföra hela listan på en rad.
    private static List<string> PerCategory(JsonElement patterns)
    {
        return patterns.GetProperty("perCategory").EnumerateArray()
            .Select(row => $"{row.GetProperty("categoryName").GetString()}:{row.GetProperty("count").GetInt32()}")
            .ToList();
    }

    // Hjälpmetod: listorna per arbetsplats som korta texter, en rad per återkommande plats,
    // t.ex. "M/S Testmönster | Mönsterhytt 1 (Hytt): 3". En arbetsplats med tom lista blir "M/S Testmönster | (inga)".
    // Ordningen är svarets egen, så ett test som jämför hela listan bevisar också ordningen.
    private static List<string> RecurringPerWorkplace(JsonElement patterns)
    {
        var rows = new List<string>();

        foreach (var workplace in patterns.GetProperty("recurringPerWorkplace").EnumerateArray())
        {
            var name = workplace.GetProperty("workplaceName").GetString();
            var locations = workplace.GetProperty("locations").EnumerateArray().ToList();

            if (locations.Count == 0)
            {
                rows.Add($"{name} | (inga)");
            }

            rows.AddRange(locations.Select(row =>
                $"{name} | {row.GetProperty("location").GetString()} ({row.GetProperty("categoryName").GetString()}): {row.GetProperty("count").GetInt32()}"));
        }

        return rows;
    }

    // Hjälpmetod: felets text ur ett ProblemDetails-svar.
    private static async Task<string?> DetailAsync(HttpResponseMessage response)
    {
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
    }

    private static Task<int> WorkplaceIdAsync(AppDbContext db, string name)
    {
        return db.Workplaces.Where(workplace => workplace.Name == name).Select(workplace => workplace.Id).SingleAsync();
    }

    private async Task<int> NeighbourRouteIdAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.Routes.Where(route => route.Name == "Testrutt Mönstergranne").Select(route => route.Id).SingleAsync();
    }
}
