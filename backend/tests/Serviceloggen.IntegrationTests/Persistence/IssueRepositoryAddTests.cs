using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests.Persistence;

// Testar att IssueRepository sparar ett nytt problem i en riktig databas.
// Testerna sparar på en egen arbetsplats ("M/S Testlagring" på "Testrutt Lagring") och inte på seed-datans fartyg.
// Databasen delas med andra testklasser som räknar och sorterar problemen på M/S Nordvåg,
// och de ska inte störas av problem som läggs till här.
// IAsyncLifetime gör att xUnit kör InitializeAsync före varje test i klassen.
[Collection(ApiCollection.Name)]
public class IssueRepositoryAddTests : IAsyncLifetime
{
    private const string TestRouteName = "Testrutt Lagring";
    private const string TestStaffNumber = "7201";

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _workplaceId;
    private int _userId;
    private int _categoryId;

    public IssueRepositoryAddTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets egen rutt, arbetsplats och användare om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        _categoryId = await db.Categories.Where(category => category.Name == "Hytt").Select(category => category.Id).SingleAsync();

        var existingUser = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == TestStaffNumber);
        if (existingUser is not null)
        {
            _userId = existingUser.Id;
            // Utropstecknet säger att värdet finns: testkontot skapas alltid med en arbetsplats, här nedanför.
            _workplaceId = existingUser.WorkplaceId!.Value;
            return;
        }

        // Varje rad sparas för sig, eftersom nästa rad behöver id-numret från den förra.
        var route = new Route(TestRouteName);
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testlagring");
        db.Workplaces.Add(ship);
        await db.SaveChangesAsync();

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var staff = new User(TestStaffNumber, "Testare", UserRole.Staff, ship.Id, hasher.Hash(ApiFactory.TestPassword));
        db.Users.Add(staff);
        await db.SaveChangesAsync();

        _workplaceId = ship.Id;
        _userId = staff.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // US-1.1, första kriteriet: problemet sparas med status Öppen, arbetsplatsen, tiden och den som loggade,
    // och historiken börjar med händelsen "Skapad".
    [Fact]
    public async Task Add_NewIssue_SavesItWithCreatedEventAndGivesItAnId()
    {
        var loggedAt = new DateTime(2026, 12, 10, 9, 30, 0, DateTimeKind.Utc);
        var issue = new Issue(_workplaceId, departureId: null, _categoryId, _userId, "Testhytt 101", "Kranen droppar.", severity: IssueSeverity.Medium, loggedAt);

        // När: problemet sparas. Det görs i ett eget "scope", alltså med en egen databasanslutning.
        await using (var saveScope = _factory.Services.CreateAsyncScope())
        {
            await saveScope.ServiceProvider.GetRequiredService<IIssueRepository>().AddAsync(issue);
        }

        // Så: problemet har fått ett id från databasen.
        Assert.True(issue.Id > 0);

        // Så: problemet går att läsa upp med en ny anslutning. Det visar att det verkligen ligger i databasen
        // och inte bara i minnet hos den anslutning som sparade.
        await using var readScope = _factory.Services.CreateAsyncScope();
        var saved = await readScope.ServiceProvider.GetRequiredService<IIssueRepository>().GetDetailsAsync(issue.Id);

        Assert.NotNull(saved);
        Assert.Equal(_workplaceId, saved.WorkplaceId);
        Assert.Equal("Testhytt 101", saved.Location);
        Assert.Equal("Kranen droppar.", saved.Description);
        Assert.Equal("Hytt", saved.CategoryName);
        Assert.Equal(IssueStatus.Open, saved.Status);
        Assert.False(saved.IsRecurring);
        Assert.Equal("Testare", saved.CreatedByName);
        Assert.Equal(loggedAt, saved.CreatedAt);

        // Så: historiken har exakt en rad, "Skapad", med samma person och tid.
        var created = Assert.Single(saved.History);
        Assert.Equal(IssueEventType.Created, created.Type);
        Assert.Equal(IssueStatus.Open, created.ToStatus);
        Assert.Equal("Testare", created.UserName);
        Assert.Equal(loggedAt, created.At);
    }

    // Ett nyss sparat problem syns direkt i listan över öppna problem på arbetsplatsen (US-1.4).
    [Fact]
    public async Task Add_NewIssue_ShowsUpAmongOpenIssuesOnTheWorkplace()
    {
        var issue = new Issue(_workplaceId, departureId: null, _categoryId, _userId, "Testhytt 102", "Lampan är trasig.", severity: IssueSeverity.Medium, DateTime.UtcNow);

        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        await issues.AddAsync(issue);

        var open = await issues.GetOpenByWorkplaceAsync(_workplaceId);

        Assert.Contains(open, item => item.Id == issue.Id);
    }

    // Problemet sparas utan avgång när ingen avgång anges, t.ex. i en terminal (US-1.7).
    [Fact]
    public async Task Add_IssueWithoutDeparture_SavesNullAsDeparture()
    {
        var issue = new Issue(_workplaceId, departureId: null, _categoryId, _userId, "Testhytt 103", "Dörren gnisslar.", severity: IssueSeverity.Medium, DateTime.UtcNow);

        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IIssueRepository>().AddAsync(issue);

        // AsNoTracking läser raden direkt ur databasen i stället för att återanvända objektet som nyss sparades.
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var departureId = await db.Issues.AsNoTracking().Where(saved => saved.Id == issue.Id).Select(saved => saved.DepartureId).SingleAsync();

        Assert.Null(departureId);
    }
}
