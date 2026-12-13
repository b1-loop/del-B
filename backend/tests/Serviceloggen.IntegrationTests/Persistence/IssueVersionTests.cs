using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests.Persistence;

// Testar att problemets versionsnummer sparas i databasen och att det fungerar som samtidighetsmarkör:
// den som sparar en ändring av ett problem som någon annan har hunnit ändra får ett fel i stället för
// att skriva över (US-1.6, fjärde kriteriet).
//
// Testerna arbetar direkt mot databasen, med en egen arbetsplats ("M/S Testversion") och ett eget konto (7701).
// "Två användare samtidigt" görs med två scope. Ett scope motsvarar ett anrop till API:t och har en egen
// AppDbContext, alltså ett eget minne av vad som har lästs ur databasen.
[Collection(ApiCollection.Name)]
public class IssueVersionTests : IAsyncLifetime
{
    private const string TestStaffNumber = "7701";

    private readonly ApiFactory _factory;
    private int _shipId;
    private int _staffId;
    private int _categoryId;

    public IssueVersionTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets rutt, fartyg och konto om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _categoryId = await db.Categories.Select(category => category.Id).FirstAsync();

        var existingStaff = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == TestStaffNumber);
        if (existingStaff is not null)
        {
            _staffId = existingStaff.Id;
            _shipId = existingStaff.WorkplaceId!.Value;
            return;
        }

        var route = new Route("Testrutt Version");
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testversion");
        db.Workplaces.Add(ship);
        await db.SaveChangesAsync();

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var staff = new User(TestStaffNumber, "Testversion", UserRole.Staff, ship.Id, hasher.Hash(ApiFactory.TestPassword));
        db.Users.Add(staff);
        await db.SaveChangesAsync();

        _shipId = ship.Id;
        _staffId = staff.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // Ett nytt problem sparas med version 1, och en kommentar sparas tillsammans med version 2.
    [Fact]
    public async Task Version_NewIssueThenComment_IsSavedAsOneThenTwo()
    {
        var issueId = await AddIssueAsync("Versionshytt 701");
        Assert.Equal(1, await ReadVersionAsync(issueId));

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
            var issue = await repository.GetByIdAsync(issueId);
            issue!.AddComment(_staffId, "Tekniker kallad.", DateTime.UtcNow);
            await repository.SaveChangesAsync();
        }

        Assert.Equal(2, await ReadVersionAsync(issueId));
    }

    // Två användare läser samma problem. Den första kommenterar och sparar. När den andra sedan försöker
    // stänga, med sin gamla bild av problemet, säger databasen nej: ingenting skrivs över.
    [Fact]
    public async Task SaveChanges_IssueWasChangedBySomeoneElseMeanwhile_ThrowsAndOverwritesNothing()
    {
        var issueId = await AddIssueAsync("Versionshytt 702");

        await using var firstScope = _factory.Services.CreateAsyncScope();
        await using var secondScope = _factory.Services.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var second = secondScope.ServiceProvider.GetRequiredService<IIssueRepository>();

        // Båda läser problemet medan det har version 1.
        var seenByFirst = await first.GetByIdAsync(issueId);
        var seenBySecond = await second.GetByIdAsync(issueId);

        // Den första kommenterar och sparar. I databasen har problemet nu version 2.
        seenByFirst!.AddComment(_staffId, "Tekniker är redan här.", DateTime.UtcNow);
        await first.SaveChangesAsync();

        // Den andra stänger, utan att ha sett kommentaren, och försöker spara.
        seenBySecond!.Close(_staffId, IssueStatus.CannotBeResolvedOnBoard, "Går inte att laga.", DateTime.UtcNow);
        // Repositoryt gör om EF Cores fel till ConflictException, som Application känner till och API:t svarar 409 på.
        await Assert.ThrowsAsync<ConflictException>(() => second.SaveChangesAsync());

        // I databasen är problemet fortfarande öppet, med den första användarens kommentar och version 2.
        await using var checkScope = _factory.Services.CreateAsyncScope();
        var db = checkScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var saved = await db.Issues.Include(issue => issue.Events).SingleAsync(issue => issue.Id == issueId);
        Assert.Equal(IssueStatus.Open, saved.Status);
        Assert.Equal(2, saved.Version);
        Assert.Equal(
            new[] { IssueEventType.Created, IssueEventType.Comment },
            saved.Events.OrderBy(issueEvent => issueEvent.At).Select(issueEvent => issueEvent.Type));
    }

    // Hjälpmetod: sparar ett öppet problem på testfartyget och lämnar tillbaka dess id.
    private async Task<int> AddIssueAsync(string location)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var issue = new Issue(_shipId, departureId: null, _categoryId, _staffId, location, "Testbeskrivning.", severity: IssueSeverity.Medium, DateTime.UtcNow.AddMinutes(-5));
        await repository.AddAsync(issue);
        return issue.Id;
    }

    // Hjälpmetod: läser versionen direkt ur databasen, med ett nytt scope så att inget gammalt minne används.
    private async Task<int> ReadVersionAsync(int issueId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Issues.Where(issue => issue.Id == issueId).Select(issue => issue.Version).SingleAsync();
    }
}
