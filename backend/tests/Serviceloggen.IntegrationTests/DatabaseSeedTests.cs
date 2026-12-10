using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;
using Serviceloggen.Infrastructure.Persistence.Seeding;

namespace Serviceloggen.IntegrationTests;

// Kontrollerar att API:t bygger upp databasen vid start: migreringarna körs och testdatan läggs in.
// Testerna bevisar också att ApiFactory fungerar, eftersom alla andra integrationstester bygger på den.

// Klassen hör till samlingen "Api" och delar därför ApiFactory, och därmed databasen,
// med de andra testklasserna i samlingen. Se ApiCollection.
[Collection(ApiCollection.Name)]
public class DatabaseSeedTests
{
    private readonly ApiFactory _factory;

    public DatabaseSeedTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Startup_EmptyDatabase_SeedsBaseData()
    {
        // Givet: en tom databas. När: API:t startar, vilket sker när vi ber om dess tjänster.
        // AppDbContext delas ut per scope, så testet öppnar ett eget, på samma sätt som DatabaseInitializer.
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Så: grunddatan finns.
        // Seed-datan slås upp på namn och räknas inte som "alla rader": databasen delas med andra testklasser,
        // och några av dem lägger till egna rutter, arbetsplatser och konton.
        var routeId = await db.Routes.Where(route => route.Name == "Göteborg–Kiel").Select(route => route.Id).SingleAsync();
        var seedWorkplaceIds = await db.Workplaces.Where(workplace => workplace.RouteId == routeId).Select(workplace => workplace.Id).ToListAsync();
        Assert.Equal(2, seedWorkplaceIds.Count);
        Assert.Equal(7, await db.Categories.CountAsync());

        // Användarna kontrolleras på sina anställningsnummer, inte på antalet rader.
        // Databasen delas med andra testklasser, och några av dem skapar egna konton.
        var seedNumbers = new[] { "1001", "1002", "1003", "2001", "2002", "2003", "3001", "9001" };
        Assert.Equal(8, await db.Users.CountAsync(user => seedNumbers.Contains(user.EmployeeNumber)));

        Assert.Equal(8, await db.Issues.CountAsync(issue => seedWorkplaceIds.Contains(issue.WorkplaceId)));

        // Så: ett av dem stängdes för ungefär elva månader sedan, så att arkivet har något att visa ett år bakåt (US-3.3, KF-4).
        // Det ligger inom det senaste året men långt utanför de senaste 30 dagarna.
        var oldest = await db.Issues
            .Where(issue => seedWorkplaceIds.Contains(issue.WorkplaceId) && issue.ClosedAt != null)
            .OrderBy(issue => issue.ClosedAt)
            .FirstAsync();
        Assert.Equal("Hytt 7312", oldest.Location);
        Assert.Equal(IssueStatus.CannotBeResolvedOnBoard, oldest.Status);
        Assert.InRange(oldest.ClosedAt!.Value, DateTime.UtcNow.AddYears(-1), DateTime.UtcNow.AddDays(-300));

        // Så: exakt ett exempelproblem är återkommande, det öppna i hytt 7312 (KF-6).
        // Markeringen har alltså klarat vägen till databasen och tillbaka.
        var recurring = await db.Issues.SingleAsync(issue => issue.IsRecurring && seedWorkplaceIds.Contains(issue.WorkplaceId));
        Assert.Equal("Hytt 7312", recurring.Location);
        Assert.Equal(IssueStatus.Open, recurring.Status);

        // Så: den ruttansvariga Sara är kopplad till rutten Göteborg–Kiel, och bara en gång (US-5.2).
        var saraId = await db.Users.Where(user => user.EmployeeNumber == "3001").Select(user => user.Id).SingleAsync();
        var saraRouteId = await db.RouteManagers.Where(rm => rm.UserId == saraId).Select(rm => rm.RouteId).SingleAsync();
        Assert.Equal("Göteborg–Kiel", await db.Routes.Where(route => route.Id == saraRouteId).Select(route => route.Name).SingleAsync());

        // Så: det finns ingen kategori för säkerhet (KF-9).
        Assert.False(await db.Categories.AnyAsync(category => category.Name == "Säkerhet"));

        // Så: lösenordet är sparat som en hash, aldrig i klartext.
        Assert.False(await db.Users.AnyAsync(user => user.PasswordHash.Contains(ApiFactory.TestPassword)));
    }

    [Fact]
    public async Task Startup_EmptyDatabase_CreatesOngoingShiftForEachWorkplace()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;

        // Testdatans två arbetsplatser. Andra testklasser lägger in egna arbetsplatser med egna skift
        // i samma databas, och de ska inte räknas här.
        var seededWorkplaceIds = await db.Workplaces
            .Where(workplace => workplace.Name == "M/S Nordvåg" || workplace.Name == "Terminal Göteborg")
            .Select(workplace => workplace.Id)
            .ToListAsync();
        Assert.Equal(2, seededWorkplaceIds.Count);

        // Så: varje arbetsplats har exakt ett skift som pågår just nu. Det behövs för överlämningen (US-2.1).
        var ongoingShifts = await db.Shifts
            .Where(shift => seededWorkplaceIds.Contains(shift.WorkplaceId) && shift.StartsAt <= now && now < shift.EndsAt)
            .ToListAsync();

        Assert.Equal(2, ongoingShifts.Count);
        Assert.Equal(2, ongoingShifts.Select(shift => shift.WorkplaceId).Distinct().Count());
    }

    // Seedern körs vid varje start av API:t. En andra körning ska inte lägga till något som redan finns:
    // varken en andra koppling mellan Sara och rutten eller nya exempelproblem.
    [Fact]
    public async Task SeedAgain_AlreadySeededDatabase_AddsNoDuplicates()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
        var routeManagersBefore = await db.RouteManagers.CountAsync();
        var routesBefore = await db.Routes.CountAsync();

        // När: seedern körs en gång till, som vid en omstart.
        await seeder.SeedAsync(ApiFactory.TestPassword, DateTime.UtcNow);

        // Så: antalet kopplingar och rutter är oförändrat.
        Assert.Equal(routeManagersBefore, await db.RouteManagers.CountAsync());
        Assert.Equal(routesBefore, await db.Routes.CountAsync());
    }

    [Fact]
    public async Task ReadIssue_WithHistory_KeepsEventsExactlyAsSaved()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // När: ett stängt problem läses upp ur databasen tillsammans med sin historik.
        // Include säger åt EF Core att hämta händelserna i samma fråga.
        var issue = await db.Issues
            .Include(i => i.Events)
            .SingleAsync(i => i.Location == "Lounge däck 9");

        // Så: problemet har kvar sin status och uppgifterna om stängningen.
        Assert.Equal(IssueStatus.Resolved, issue.Status);
        Assert.NotNull(issue.ClosedById);
        Assert.NotNull(issue.ClosedAt);

        // Så: historiken har exakt de två händelser som sparades, i rätt ordning.
        // Hade EF Core använt den vanliga konstruktorn vid läsningen hade det funnits en extra "Created".
        var events = issue.Events.OrderBy(e => e.At).ToList();
        Assert.Equal(2, events.Count);
        Assert.Equal(IssueEventType.Created, events[0].Type);
        Assert.Equal(IssueEventType.Closed, events[1].Type);
        Assert.Equal("Routern startades om. Nätet fungerar igen.", events[1].Comment);

        // Så: tiderna kommer tillbaka som UTC.
        Assert.Equal(DateTimeKind.Utc, issue.CreatedAt.Kind);
    }
}
