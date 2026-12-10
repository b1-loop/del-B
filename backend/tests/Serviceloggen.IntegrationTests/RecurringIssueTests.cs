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

// Testar regeln om återkommande problem (KF-6, issue #55) genom hela kedjan: ett problem som loggas märks som
// återkommande om samma arbetsplats, kategori och plats har loggats de senaste 30 dagarna.
//
// Klassen har en egen rutt, "Testrutt Åter", med två fartyg: "M/S Teståter" där testkontot 7501 loggar,
// och "M/S Testannan" som bara finns för att visa att en annan arbetsplats inte räknas.
// Tidigare problem läggs in direkt i databasen, eftersom API:t alltid sätter tiden till "nu"
// och testerna behöver problem som är 29 eller 31 dagar gamla.
// Varje test använder en egen plats ("Återhytt 501", "Återhytt 502" ...), så att testerna inte påverkar varandra.
[Collection(ApiCollection.Name)]
public class RecurringIssueTests : IAsyncLifetime
{
    private const string TestRouteName = "Testrutt Åter";
    private const string TestStaffNumber = "7501";

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _shipId;
    private int _otherShipId;
    private int _staffId;

    public RecurringIssueTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets rutt, två fartyg och ett konto om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var existingStaff = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == TestStaffNumber);
        if (existingStaff is not null)
        {
            _staffId = existingStaff.Id;
            _shipId = existingStaff.WorkplaceId!.Value;
            _otherShipId = await db.Workplaces.Where(workplace => workplace.Name == "M/S Testannan").Select(workplace => workplace.Id).SingleAsync();
            return;
        }

        var route = new Route(TestRouteName);
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Teståter");
        var otherShip = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testannan");
        db.Workplaces.AddRange(ship, otherShip);
        await db.SaveChangesAsync();

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var staff = new User(TestStaffNumber, "Teståter", UserRole.Staff, ship.Id, hasher.Hash(ApiFactory.TestPassword));
        db.Users.Add(staff);
        await db.SaveChangesAsync();

        _shipId = ship.Id;
        _otherShipId = otherShip.Id;
        _staffId = staff.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // Issue #55, första punkten: samma kategori och plats loggas två gånger. Det första problemet är inte återkommande,
    // det andra är det. Det första ändras inte i efterhand.
    [Fact]
    public async Task LogIssue_SameCategoryAndLocationTwice_SecondIsRecurringAndFirstIsNot()
    {
        var client = await _factory.CreateClientForAsync(TestStaffNumber);

        var firstId = await LogAsync(client, "Hytt", "Återhytt 501");
        var secondId = await LogAsync(client, "Hytt", "Återhytt 501");

        Assert.False(await IsRecurringAsync(client, firstId));
        Assert.True(await IsRecurringAsync(client, secondId));
    }

    // US-1.4, första kriteriet: det återkommande problemet visas före andra i listan över öppna problem,
    // nu utan att någon har märkt det för hand.
    [Fact]
    public async Task LogIssue_RecurringIssue_IsListedBeforeOlderNonRecurringIssues()
    {
        var client = await _factory.CreateClientForAsync(TestStaffNumber);

        // Givet: ett vanligt problem loggas först, sedan samma plats två gånger.
        var ordinaryId = await LogAsync(client, "Butik", "Återbutik 502");
        await LogAsync(client, "Hytt", "Återhytt 502");
        var recurringId = await LogAsync(client, "Hytt", "Återhytt 502");

        var list = (await client.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_shipId}/issues")).EnumerateArray().ToList();
        var ids = list.Select(item => item.GetProperty("id").GetInt32()).ToList();

        // Så: det återkommande står före det vanliga, fast det vanliga är äldre.
        Assert.True(ids.IndexOf(recurringId) < ids.IndexOf(ordinaryId));
    }

    // Issue #55, andra punkten: "återhytt  503" med små bokstäver och två mellanslag räknas som samma plats som "Återhytt 503".
    // Platsen sparas och visas ändå så som den skrevs.
    [Fact]
    public async Task LogIssue_SameLocationWithOtherCaseAndSpaces_IsRecurringAndKeepsItsOwnSpelling()
    {
        var client = await _factory.CreateClientForAsync(TestStaffNumber);
        await LogAsync(client, "Hytt", "Återhytt 503");

        var secondId = await LogAsync(client, "Hytt", "återhytt  503");

        var issue = await client.GetFromJsonAsync<JsonElement>($"/api/issues/{secondId}");
        Assert.True(issue.GetProperty("isRecurring").GetBoolean());
        Assert.Equal("återhytt  503", issue.GetProperty("location").GetString());
    }

    // Issue #55, tredje punkten: ett tidigare problem som är 29 dagar gammalt räknas, ett som är 31 dagar gammalt gör det inte.
    [Theory]
    [InlineData(29, "Återhytt 504", true)]
    [InlineData(31, "Återhytt 505", false)]
    public async Task LogIssue_EarlierIssueNearTheThirtyDayLimit_CountsOnlyWithinTheWindow(int daysAgo, string location, bool expectedRecurring)
    {
        await AddEarlierIssueAsync(_shipId, "Hytt", location, DateTime.UtcNow.AddDays(-daysAgo));
        var client = await _factory.CreateClientForAsync(TestStaffNumber);

        var issueId = await LogAsync(client, "Hytt", location);

        Assert.Equal(expectedRecurring, await IsRecurringAsync(client, issueId));
    }

    // Issue #55, tredje punkten: samma kategori och plats på en annan arbetsplats räknas inte.
    [Fact]
    public async Task LogIssue_SameLocationOnAnotherWorkplace_IsNotRecurring()
    {
        await AddEarlierIssueAsync(_otherShipId, "Hytt", "Återhytt 506", DateTime.UtcNow.AddDays(-1));
        var client = await _factory.CreateClientForAsync(TestStaffNumber);

        var issueId = await LogAsync(client, "Hytt", "Återhytt 506");

        Assert.False(await IsRecurringAsync(client, issueId));
    }

    // Samma plats i en annan kategori räknas inte: ett wifi-problem i hytten gör inte ett låsproblem återkommande.
    [Fact]
    public async Task LogIssue_SameLocationInAnotherCategory_IsNotRecurring()
    {
        var client = await _factory.CreateClientForAsync(TestStaffNumber);
        await LogAsync(client, "Wifi", "Återhytt 507");

        var issueId = await LogAsync(client, "Hytt", "Återhytt 507");

        Assert.False(await IsRecurringAsync(client, issueId));
    }

    // Beslut 41: ett tidigare problem räknas även när det är stängt. Felet lagades för tio dagar sedan och är nu tillbaka.
    [Fact]
    public async Task LogIssue_EarlierIssueIsClosed_IsStillRecurring()
    {
        await AddEarlierIssueAsync(_shipId, "Hytt", "Återhytt 508", DateTime.UtcNow.AddDays(-10), close: true);
        var client = await _factory.CreateClientForAsync(TestStaffNumber);

        var issueId = await LogAsync(client, "Hytt", "Återhytt 508");

        Assert.True(await IsRecurringAsync(client, issueId));
    }

    // Hjälpmetod: loggar ett problem genom API:t och lämnar tillbaka dess id.
    private async Task<int> LogAsync(HttpClient client, string categoryName, string location)
    {
        var categories = await client.GetFromJsonAsync<JsonElement>("/api/categories");
        var categoryId = categories.EnumerateArray()
            .Single(category => category.GetProperty("name").GetString() == categoryName)
            .GetProperty("id").GetInt32();

        var response = await client.PostAsJsonAsync($"/api/workplaces/{_shipId}/issues", new
        {
            categoryId,
            location,
            description = "Testbeskrivning.",
            // Flera tester loggar samma plats, och det här testet handlar inte om dubblettvarningen (US-1.3).
            // Därför svarar hjälpmetoden "Spara ändå" i förväg. Varningen testas i DuplicateIssueTests.
            confirmDuplicate = true
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    // Hjälpmetod: frågar API:t om ett problem är märkt som återkommande.
    private static async Task<bool> IsRecurringAsync(HttpClient client, int issueId)
    {
        var issue = await client.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        return issue.GetProperty("isRecurring").GetBoolean();
    }

    // Hjälpmetod: lägger in ett tidigare problem direkt i databasen, med en tid i det förflutna.
    // Med "close: true" stängs det en timme efter att det loggades.
    private async Task AddEarlierIssueAsync(int workplaceId, string categoryName, string location, DateTime createdAt, bool close = false)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var categoryId = await db.Categories.Where(category => category.Name == categoryName).Select(category => category.Id).SingleAsync();

        var issue = new Issue(workplaceId, departureId: null, categoryId, _staffId, location, "Tidigare problem.", createdAt);
        if (close)
        {
            issue.Close(_staffId, IssueStatus.Resolved, "Lagades då.", createdAt.AddHours(1));
        }

        db.Issues.Add(issue);
        await db.SaveChangesAsync();
    }
}
