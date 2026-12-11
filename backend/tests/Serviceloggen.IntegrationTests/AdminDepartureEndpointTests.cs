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

// Testar /api/admin/ships och /api/admin/departures genom hela kedjan (#49).
//
// Klassen har en egen rutt, "Testrutt Admin", med fartyget "M/S Testadmin", en terminal och kontot 8901 (personal på fartyget).
// Admin är seed-datans konto 9001. Varje test lägger sina avgångar på en egen dag långt fram i tiden,
// så att testerna inte krockar med varandra fast de delar fartyg.
[Collection(ApiCollection.Name)]
public class AdminDepartureEndpointTests : IAsyncLifetime
{
    private const string AdminNumber = "9001";
    private const string StaffNumber = "8901";

    private readonly ApiFactory _factory;

    // Sätts i InitializeAsync.
    private int _shipId;
    private int _terminalId;

    public AdminDepartureEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar klassens egen rutt, fartyg, terminal och konto om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var staff = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == StaffNumber);
        if (staff is null)
        {
            var route = new Domain.Entities.Route("Testrutt Admin");
            db.Routes.Add(route);
            await db.SaveChangesAsync();

            var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testadmin");
            db.Workplaces.AddRange(ship, new Workplace(route.Id, WorkplaceType.Terminal, "Terminal Testadmin"));
            await db.SaveChangesAsync();

            var passwordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(ApiFactory.TestPassword);
            staff = new User(StaffNumber, "Testadmin Personal", UserRole.Staff, ship.Id, passwordHash);
            db.Users.Add(staff);
            await db.SaveChangesAsync();
        }

        _shipId = staff.WorkplaceId!.Value;
        var routeId = await db.Workplaces.Where(workplace => workplace.Id == _shipId).Select(workplace => workplace.RouteId).SingleAsync();
        _terminalId = await db.Workplaces.Where(workplace => workplace.RouteId == routeId && workplace.Type == WorkplaceType.Terminal).Select(workplace => workplace.Id).SingleAsync();
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // En tidpunkt klockan 08:00 UTC ett visst antal dagar fram. Varje test använder sitt eget antal dagar.
    private static DateTime Day(int daysAhead) => DateTime.UtcNow.Date.AddDays(daysAhead).AddHours(8);

    private object Departure(DateTime departsAt, DateTime arrivesAt) => new { shipId = _shipId, departsAt, arrivesAt };

    private async Task<int> CountDeparturesAsync(int shipId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.Departures.CountAsync(departure => departure.ShipId == shipId);
    }

    // ---- Första kriteriet: admin lägger in en avgång, och den pågår när tiden är inne ----

    [Fact]
    public async Task Create_Admin_Returns201AndSavesTheDepartureWithACode()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var response = await admin.PostAsJsonAsync("/api/admin/departures", Departure(Day(100), Day(100).AddHours(4)));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("M/S Testadmin", body.GetProperty("shipName").GetString());
        Assert.Equal("Testrutt Admin", body.GetProperty("routeName").GetString());
        Assert.Equal(Day(100), body.GetProperty("departsAt").GetDateTime().ToUniversalTime());
        Assert.True(Domain.Entities.Departure.IsPublicCode(body.GetProperty("publicCode").GetString()));
    }

    // "Syns som pågående när tiden är inne": testet kan inte vänta på klockan, så avgången som admin lade in
    // flyttas i databasen till att ha gått för en timme sedan. Personalen på fartyget ser den då i sin översikt,
    // och passagerarsidan svarar på dess kod.
    [Fact]
    public async Task Create_WhenItsTimeComes_TheDepartureIsShownAsOngoingOnTheShip()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);
        var created = await (await admin.PostAsJsonAsync("/api/admin/departures", Departure(Day(110), Day(110).AddHours(4)))).Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetInt32();
        var staff = await _factory.CreateClientForAsync(StaffNumber);

        var before = await staff.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_shipId}");
        Assert.Equal(JsonValueKind.Null, before.GetProperty("ongoingDeparture").ValueKind);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var departure = await db.Departures.SingleAsync(candidate => candidate.Id == id);
            db.Entry(departure).Property(candidate => candidate.DepartsAt).CurrentValue = DateTime.UtcNow.AddHours(-1);
            db.Entry(departure).Property(candidate => candidate.ArrivesAt).CurrentValue = DateTime.UtcNow.AddHours(3);
            await db.SaveChangesAsync();
        }

        try
        {
            var after = await staff.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_shipId}");
            Assert.Equal(id, after.GetProperty("ongoingDeparture").GetProperty("id").GetInt32());

            var publicPage = await _factory.CreateClient().GetAsync($"/api/public/departures/{created.GetProperty("publicCode").GetString()}/messages");
            Assert.Equal(HttpStatusCode.OK, publicPage.StatusCode);
        }
        finally
        {
            // Avgången flyttas tillbaka till det förflutna, så att fartyget inte har en pågående avgång i de andra testerna.
            await using var scope = _factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var departure = await db.Departures.SingleAsync(candidate => candidate.Id == id);
            db.Entry(departure).Property(candidate => candidate.DepartsAt).CurrentValue = DateTime.UtcNow.AddDays(-3);
            db.Entry(departure).Property(candidate => candidate.ArrivesAt).CurrentValue = DateTime.UtcNow.AddDays(-3).AddHours(4);
            await db.SaveChangesAsync();
        }
    }

    // En tid med tidszon räknas om till UTC: 09:00 i +01:00 är 08:00 UTC.
    [Fact]
    public async Task Create_TimesWithTimeZone_AreStoredInUtc()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);
        var day = Day(120).ToString("yyyy-MM-dd");

        var response = await admin.PostAsJsonAsync("/api/admin/departures", new { shipId = _shipId, departsAt = $"{day}T09:00:00+01:00", arrivesAt = $"{day}T13:00:00+01:00" });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(Day(120), body.GetProperty("departsAt").GetDateTime().ToUniversalTime());
    }

    // ---- Andra kriteriet: det som inte går att lägga in ----

    // Varje fel ger 400 med en svensk förklaring, och ingen avgång skapas.
    [Fact]
    public async Task Create_InvalidDeparture_Returns400WithTheReasonAndSavesNothing()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);
        var before = await CountDeparturesAsync(_shipId);
        var day = Day(130).ToString("yyyy-MM-dd");

        var cases = new (object Body, string Expected)[]
        {
            (new { departsAt = Day(130), arrivesAt = Day(130).AddHours(4) }, "Välj ett fartyg."),
            (new { shipId = _terminalId, departsAt = Day(130), arrivesAt = Day(130).AddHours(4) }, "Välj ett fartyg."),
            (new { shipId = 999999, departsAt = Day(130), arrivesAt = Day(130).AddHours(4) }, "Välj ett fartyg."),
            (new { shipId = _shipId, departsAt = Day(130) }, "Ange både avgångstid och ankomsttid."),
            (new { shipId = _shipId, departsAt = Day(130), arrivesAt = Day(130) }, "Ankomsttiden måste ligga efter avgångstiden."),
            (new { shipId = _shipId, departsAt = Day(130), arrivesAt = Day(130).AddHours(-2) }, "Ankomsttiden måste ligga efter avgångstiden."),
            (new { shipId = _shipId, departsAt = DateTime.UtcNow.AddHours(-1), arrivesAt = DateTime.UtcNow.AddHours(3) }, "Avgångstiden måste ligga framåt i tiden."),
            (new { shipId = _shipId, departsAt = $"{day}T08:00:00", arrivesAt = $"{day}T12:00:00" }, "Tiderna måste anges i UTC eller med tidszon.")
        };

        foreach (var (body, expected) in cases)
        {
            var response = await admin.PostAsJsonAsync("/api/admin/departures", body);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(expected, problem.GetProperty("detail").GetString());
        }

        Assert.Equal(before, await CountDeparturesAsync(_shipId));
        Assert.Equal(0, await CountDeparturesAsync(_terminalId));
    }

    // En tid som inte går att läsa alls får svaret från säkerhetsgenomgången, utan interna detaljer.
    [Fact]
    public async Task Create_UnreadableTime_Returns400WithoutInternalDetails()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var response = await admin.PostAsJsonAsync("/api/admin/departures", new { shipId = _shipId, departsAt = "i morgon bitti", arrivesAt = "senare" });
        var raw = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Anropet gick inte att läsa", raw);
        Assert.DoesNotContain("System.", raw);
    }

    // Fartyget kan inte vara ute på två resor samtidigt: 409, och bara den första avgången finns.
    [Fact]
    public async Task Create_OverlappingAnotherDepartureOfTheShip_Returns409AndSavesNothing()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);
        var first = await admin.PostAsJsonAsync("/api/admin/departures", Departure(Day(140), Day(140).AddHours(4)));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var before = await CountDeparturesAsync(_shipId);

        var overlapping = await admin.PostAsJsonAsync("/api/admin/departures", Departure(Day(140).AddHours(2), Day(140).AddHours(6)));
        var problem = await overlapping.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Conflict, overlapping.StatusCode);
        Assert.Equal("Fartyget har redan en avgång under den tiden.", problem.GetProperty("detail").GetString());
        Assert.Equal(before, await CountDeparturesAsync(_shipId));

        // Direkt efter den första går bra.
        var after = await admin.PostAsJsonAsync("/api/admin/departures", Departure(Day(140).AddHours(4), Day(140).AddHours(8)));
        Assert.Equal(HttpStatusCode.Created, after.StatusCode);
    }

    // ---- Tredje kriteriet: listan ----

    // Listan har den nya avgången, med fartyg och rutt, och är sorterad tidigast först.
    [Fact]
    public async Task GetDepartures_Admin_ListsCurrentAndUpcomingEarliestFirst()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);
        var created = await (await admin.PostAsJsonAsync("/api/admin/departures", Departure(Day(150), Day(150).AddHours(4)))).Content.ReadFromJsonAsync<JsonElement>();

        var list = (await admin.GetFromJsonAsync<JsonElement>("/api/admin/departures")).EnumerateArray().ToList();

        var mine = list.Single(item => item.GetProperty("id").GetInt32() == created.GetProperty("id").GetInt32());
        Assert.Equal("M/S Testadmin", mine.GetProperty("shipName").GetString());
        var times = list.Select(item => item.GetProperty("departsAt").GetDateTime()).ToList();
        Assert.Equal(times.OrderBy(time => time), times);
        Assert.All(list, item => Assert.True(item.GetProperty("arrivesAt").GetDateTime().ToUniversalTime() > DateTime.UtcNow.AddMinutes(-1)));
    }

    // Fartygslistan har fartyg men inga terminaler.
    [Fact]
    public async Task GetShips_Admin_ListsShipsButNoTerminals()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var ids = (await admin.GetFromJsonAsync<JsonElement>("/api/admin/ships")).EnumerateArray().Select(ship => ship.GetProperty("id").GetInt32()).ToList();

        Assert.Contains(_shipId, ids);
        Assert.DoesNotContain(_terminalId, ids);
    }

    // ---- Fjärde kriteriet: andra roller får 403 ----

    // Personal, skiftledare och ruttansvarig nekas på alla tre admin-endpoints, och ingen avgång skapas.
    [Theory]
    [InlineData("1001")]
    [InlineData("1002")]
    [InlineData("3001")]
    public async Task AdminEndpoints_AnyRoleButAdmin_Return403AndSaveNothing(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);
        var before = await CountDeparturesAsync(_shipId);

        var ships = await client.GetAsync("/api/admin/ships");
        var list = await client.GetAsync("/api/admin/departures");
        var create = await client.PostAsJsonAsync("/api/admin/departures", Departure(Day(160), Day(160).AddHours(4)));
        var problem = await create.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Forbidden, ships.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal("Bara admin får lägga in avgångar.", problem.GetProperty("detail").GetString());
        Assert.Equal(before, await CountDeparturesAsync(_shipId));
    }

    // Utan token kommer inget av anropen fram.
    [Fact]
    public async Task AdminEndpoints_WithoutToken_Return401()
    {
        var anonymous = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/ships")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/departures")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/admin/departures", Departure(Day(170), Day(170).AddHours(4)))).StatusCode);
    }

    // Beslut 27 gäller fortfarande: admin har fått avgångarna, men ser inga problem och skickar inga meddelanden.
    [Fact]
    public async Task Admin_StillCannotSeeIssuesOrSendMessages()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var issues = await admin.GetAsync($"/api/workplaces/{_shipId}/issues");
        var message = await admin.PostAsJsonAsync("/api/departures/1/messages", new { text = "Från admin.", visibleFor = "OneHour" });

        Assert.Equal(HttpStatusCode.Forbidden, issues.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, message.StatusCode);
    }
}