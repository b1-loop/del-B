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

// Testar GET /api/routes/{id}/metrics genom hela kedjan: token, controller, MetricsService och frågorna mot databasen.
// Testerna bevisar att de två mätvärdena från Del A:s tekniska plan räknas ur databasen, att bara ruttens egna rader
// kommer med, och att bara ruttens ansvariga får se dem (behörighetsmatrisen, MB-3).
//
// Klassen har tre egna rutter:
// - "Testrutt Mätvärden" med fartyget "M/S Testmätning" och terminalen "Terminal Testmätning".
//   Konton: 8501 (ruttansvarig), 8503 (personal på fartyget), 8504 och 8505 (skiftledare på fartyget).
// - "Testrutt Mätgranne" med fartyget "M/S Testmätgranne". Konto: 8502 (ruttansvarig).
// - "Testrutt Mättom" utan arbetsplatser. Konto: 8506 (ruttansvarig).
//
// Raderna läggs in direkt i databasen med bestämda datum, eftersom API:t alltid loggar "nu"
// och testerna behöver veta exakt vilken månad varje problem hör till. Inget test ändrar datan.
//
// Det som finns på "Testrutt Mätvärden":
//   September 2026: fyra problem (tre på fartyget, ett i terminalen), två av dem återkommande.
//   Oktober 2026: två problem, inget återkommande.
//   Ett återkommande problem 23:30 UTC den 31 oktober. Det är 00:30 den 1 november i Sverige och hör till november.
//   Överlämningar: kvitterad efter 10 min, efter exakt 30 min, efter 45 min, aldrig kvitterad (gammal),
//   och en som lämnades för två minuter sedan och ännu inte är kvitterad.
// Grannrutten har tre återkommande problem i september och en överlämning som kvitterades efter 5 minuter.
// De ska aldrig synas i svaren för "Testrutt Mätvärden".
[Collection(ApiCollection.Name)]
public class RouteMetricsTests : IAsyncLifetime
{
    private const string RouteManagerNumber = "8501";
    private const string NeighbourRouteManagerNumber = "8502";
    private const string StaffNumber = "8503";
    private const string ShiftLeaderNumber = "8504";
    private const string SecondShiftLeaderNumber = "8505";
    private const string EmptyRouteManagerNumber = "8506";

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _routeId;
    private int _neighbourRouteId;
    private int _emptyRouteId;

    public RouteMetricsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets rutter, arbetsplatser, konton, problem, skift och överlämningar om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var existingRoute = await db.Routes.SingleOrDefaultAsync(r => r.Name == "Testrutt Mätvärden");
        if (existingRoute is not null)
        {
            _routeId = existingRoute.Id;
            _neighbourRouteId = await RouteIdAsync(db, "Testrutt Mätgranne");
            _emptyRouteId = await RouteIdAsync(db, "Testrutt Mättom");
            return;
        }

        var route = new Route("Testrutt Mätvärden");
        var neighbourRoute = new Route("Testrutt Mätgranne");
        var emptyRoute = new Route("Testrutt Mättom");
        db.Routes.AddRange(route, neighbourRoute, emptyRoute);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testmätning");
        var terminal = new Workplace(route.Id, WorkplaceType.Terminal, "Terminal Testmätning");
        var neighbourShip = new Workplace(neighbourRoute.Id, WorkplaceType.Ship, "M/S Testmätgranne");
        db.Workplaces.AddRange(ship, terminal, neighbourShip);
        await db.SaveChangesAsync();

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var passwordHash = hasher.Hash(ApiFactory.TestPassword);
        var routeManager = new User(RouteManagerNumber, "Testmätning Ruttansvarig", UserRole.RouteManager, workplaceId: null, passwordHash);
        var neighbourRouteManager = new User(NeighbourRouteManagerNumber, "Testmätning Granne", UserRole.RouteManager, workplaceId: null, passwordHash);
        var emptyRouteManager = new User(EmptyRouteManagerNumber, "Testmätning Tom", UserRole.RouteManager, workplaceId: null, passwordHash);
        var staff = new User(StaffNumber, "Testmätning Personal", UserRole.Staff, ship.Id, passwordHash);
        var shiftLeader = new User(ShiftLeaderNumber, "Testmätning Skiftledare", UserRole.ShiftLeader, ship.Id, passwordHash);
        var secondShiftLeader = new User(SecondShiftLeaderNumber, "Testmätning Skiftledare Två", UserRole.ShiftLeader, ship.Id, passwordHash);
        db.Users.AddRange(routeManager, neighbourRouteManager, emptyRouteManager, staff, shiftLeader, secondShiftLeader);
        await db.SaveChangesAsync();

        db.RouteManagers.AddRange(
            new RouteManager(route.Id, routeManager.Id),
            new RouteManager(neighbourRoute.Id, neighbourRouteManager.Id),
            new RouteManager(emptyRoute.Id, emptyRouteManager.Id));

        var categoryId = await db.Categories.Where(category => category.Name == "Hytt").Select(category => category.Id).SingleAsync();
        var number = 0;

        // Hjälpfunktion: ett problem som loggades vid en bestämd tidpunkt i UTC. Varje problem får en egen plats.
        Issue Logged(int workplaceId, DateTime at, bool recurring = false)
        {
            var issue = new Issue(workplaceId, departureId: null, categoryId, staff.Id, $"Mätplats {++number}", "Testbeskrivning.", severity: IssueSeverity.Medium, at);
            if (recurring)
            {
                issue.MarkAsRecurring();
            }

            return issue;
        }

        db.Issues.AddRange(
            // September: fyra problem, två återkommande. Ett av dem ligger i terminalen, för att visa att hela rutten räknas.
            Logged(ship.Id, Utc(2026, 9, 3), recurring: true),
            Logged(ship.Id, Utc(2026, 9, 10)),
            Logged(ship.Id, Utc(2026, 9, 17)),
            Logged(terminal.Id, Utc(2026, 9, 24), recurring: true),
            // Oktober: två problem, inget återkommande.
            Logged(ship.Id, Utc(2026, 10, 5)),
            Logged(terminal.Id, Utc(2026, 10, 12)),
            // 23:30 UTC den 31 oktober är 00:30 den 1 november i Sverige (vintertid). Problemet hör till november.
            Logged(ship.Id, new DateTime(2026, 10, 31, 23, 30, 0, DateTimeKind.Utc), recurring: true),
            // Grannrutten: tre återkommande i september. De får inte räknas in ovan.
            Logged(neighbourShip.Id, Utc(2026, 9, 5), recurring: true),
            Logged(neighbourShip.Id, Utc(2026, 9, 6), recurring: true),
            Logged(neighbourShip.Id, Utc(2026, 9, 7), recurring: true));

        // Ett skift kan bara lämnas över en gång, så varje överlämning får ett eget skift.
        // Hjälpfunktion: ett skift som började vid "start", lämnades över åtta timmar senare
        // och kvitterades efter så många minuter (null = aldrig).
        async Task HandedOverAsync(int workplaceId, DateTime start, double? acknowledgedAfterMinutes)
        {
            var shift = new Shift(workplaceId, shiftLeader.Id, start, start.AddHours(8));
            db.Shifts.Add(shift);
            await db.SaveChangesAsync();

            var handedOverAt = start.AddHours(8);
            var handover = new Handover(shift.Id, toShiftId: null, shiftLeader.Id, "Testöverlämning.", handedOverAt, Array.Empty<int>());
            if (acknowledgedAfterMinutes is { } minutes)
            {
                // Kvitteras av en annan skiftledare, eftersom man inte kan kvittera sin egen överlämning.
                handover.Acknowledge(secondShiftLeader.Id, handedOverAt.AddMinutes(minutes));
            }

            db.Handovers.Add(handover);
        }

        await HandedOverAsync(ship.Id, Utc(2026, 9, 3), acknowledgedAfterMinutes: 10);
        await HandedOverAsync(ship.Id, Utc(2026, 9, 4), acknowledgedAfterMinutes: 30);
        await HandedOverAsync(ship.Id, Utc(2026, 9, 5), acknowledgedAfterMinutes: 45);
        // Terminalens överlämning kvitterades aldrig. Den visar också att terminalen räknas med i ruttens värde.
        await HandedOverAsync(terminal.Id, Utc(2026, 9, 6), acknowledgedAfterMinutes: null);
        // Lämnades för två minuter sedan och är inte kvitterad. Den kan fortfarande hinna och ska inte räknas än.
        await HandedOverAsync(ship.Id, DateTime.UtcNow.AddHours(-8).AddMinutes(-2), acknowledgedAfterMinutes: null);
        // Grannrutten: kvitterad efter fem minuter. Den får inte räknas in ovan.
        await HandedOverAsync(neighbourShip.Id, Utc(2026, 9, 3), acknowledgedAfterMinutes: 5);
        await db.SaveChangesAsync();

        _routeId = route.Id;
        _neighbourRouteId = neighbourRoute.Id;
        _emptyRouteId = emptyRoute.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // ---- Mätvärde 1: andel återkommande problem per månad ----

    // Del A: "antal problem med isRecurring = true, delat med alla problem, per månad", för rutten.
    // Fartygets och terminalens problem räknas ihop, grannruttens är inte med, och månaden avgörs av svensk tid.
    [Fact]
    public async Task GetMetrics_RouteManager_GetsShareOfRecurringIssuesPerMonth()
    {
        var routeManager = await _factory.CreateClientForAsync(RouteManagerNumber);

        var metrics = await GetAsync(routeManager, _routeId);

        Assert.Equal("Testrutt Mätvärden", metrics.GetProperty("routeName").GetString());
        Assert.Equal(
            new[] { "2026-9: 2 av 4 = 50 %", "2026-10: 0 av 2 = 0 %", "2026-11: 1 av 1 = 100 %" },
            Months(metrics));
    }

    // ---- Mätvärde 2: andel överlämningar som kvitteras inom 30 minuter ----

    // Del A: "acknowledgedAt − handedOverAt per överlämning". Av ruttens fyra avgjorda överlämningar är två i tid
    // (10 minuter och exakt 30), och två för sena (45 minuter och aldrig kvitterad). Den som är två minuter gammal räknas inte än.
    [Fact]
    public async Task GetMetrics_RouteManager_GetsShareOfHandoversAcknowledgedInTime()
    {
        var routeManager = await _factory.CreateClientForAsync(RouteManagerNumber);

        var handovers = (await GetAsync(routeManager, _routeId)).GetProperty("handovers");

        Assert.Equal(4, handovers.GetProperty("counted").GetInt32());
        Assert.Equal(2, handovers.GetProperty("inTime").GetInt32());
        Assert.Equal(50, handovers.GetProperty("percent").GetInt32());
        Assert.Equal(1, handovers.GetProperty("stillWithinTime").GetInt32());
        Assert.Equal(90, handovers.GetProperty("targetPercent").GetInt32());
    }

    // ---- Varje rutt för sig ----

    // Grannruttens ansvariga ser bara sin egen rutt: tre återkommande av tre, och en överlämning i tid.
    [Fact]
    public async Task GetMetrics_NeighbourRouteManager_GetsOnlyTheirOwnRoute()
    {
        var neighbour = await _factory.CreateClientForAsync(NeighbourRouteManagerNumber);

        var metrics = await GetAsync(neighbour, _neighbourRouteId);

        Assert.Equal(new[] { "2026-9: 3 av 3 = 100 %" }, Months(metrics));
        Assert.Equal(1, metrics.GetProperty("handovers").GetProperty("counted").GetInt32());
        Assert.Equal(100, metrics.GetProperty("handovers").GetProperty("percent").GetInt32());
    }

    // En rutt utan problem och överlämningar ger 200 med en tom lista och ingen andel.
    // "percent" är null i svaret: 0 av 0 är inte 0 %.
    [Fact]
    public async Task GetMetrics_RouteWithoutData_Returns200WithNoPercent()
    {
        var emptyRouteManager = await _factory.CreateClientForAsync(EmptyRouteManagerNumber);

        var metrics = await GetAsync(emptyRouteManager, _emptyRouteId);

        Assert.Empty(Months(metrics));
        Assert.Equal(0, metrics.GetProperty("handovers").GetProperty("counted").GetInt32());
        Assert.Equal(JsonValueKind.Null, metrics.GetProperty("handovers").GetProperty("percent").ValueKind);
    }

    // ---- Det som ska nekas (behörighetsmatrisen, MB-3) ----

    // Personal och skiftledare på ruttens eget fartyg får inte se mätvärdena.
    [Theory]
    [InlineData(StaffNumber)]
    [InlineData(ShiftLeaderNumber)]
    public async Task GetMetrics_StaffAndShiftLeaderOnTheRoute_Get403(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.GetAsync($"/api/routes/{_routeId}/metrics");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // En ruttansvarig får inte se en annan rutts mätvärden, och svaret innehåller inget av dem.
    [Fact]
    public async Task GetMetrics_RouteManagerOfAnotherRoute_Gets403WithoutAnyNumbers()
    {
        var neighbour = await _factory.CreateClientForAsync(NeighbourRouteManagerNumber);

        var response = await neighbour.GetAsync($"/api/routes/{_routeId}/metrics");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("recurringPerMonth", body);
        Assert.DoesNotContain("Testrutt Mätvärden", body);
    }

    // En rutt som inte finns ger exakt samma svar som en rutt som är någon annans,
    // så att svaret inte avslöjar vilka rutter som finns (MB-3).
    [Fact]
    public async Task GetMetrics_RouteThatDoesNotExist_GivesTheSameAnswerAsSomeoneElsesRoute()
    {
        var routeManager = await _factory.CreateClientForAsync(RouteManagerNumber);

        var missing = await routeManager.GetAsync("/api/routes/999999/metrics");
        var someoneElses = await routeManager.GetAsync($"/api/routes/{_neighbourRouteId}/metrics");

        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, someoneElses.StatusCode);
        Assert.Equal(await DetailAsync(someoneElses), await DetailAsync(missing));
    }

    // Utan token kommer man inte ens fram till behörighetsregeln.
    [Fact]
    public async Task GetMetrics_WithoutToken_Gets401()
    {
        var anonymous = _factory.CreateClient();

        var response = await anonymous.GetAsync($"/api/routes/{_routeId}/metrics");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Hjälpmetod: hämtar mätvärdena i ett anrop som ska gå igenom.
    private static async Task<JsonElement> GetAsync(HttpClient client, int routeId)
    {
        var response = await client.GetAsync($"/api/routes/{routeId}/metrics");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    // Hjälpmetod: månaderna som korta texter, t.ex. "2026-9: 2 av 4 = 50 %", så att ett test kan jämföra hela listan på en rad.
    private static List<string> Months(JsonElement metrics)
    {
        return metrics.GetProperty("recurringPerMonth").EnumerateArray()
            .Select(row => $"{row.GetProperty("year").GetInt32()}-{row.GetProperty("month").GetInt32()}: "
                + $"{row.GetProperty("recurringIssues").GetInt32()} av {row.GetProperty("totalIssues").GetInt32()} = {row.GetProperty("percent").GetInt32()} %")
            .ToList();
    }

    // Hjälpmetod: felets text ur ett ProblemDetails-svar.
    private static async Task<string?> DetailAsync(HttpResponseMessage response)
    {
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
    }

    // Hjälpmetod: klockan 12 en viss dag i UTC, långt från månadsskiften.
    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 12, 0, 0, DateTimeKind.Utc);

    private static Task<int> RouteIdAsync(AppDbContext db, string name)
    {
        return db.Routes.Where(route => route.Name == name).Select(route => route.Id).SingleAsync();
    }
}
