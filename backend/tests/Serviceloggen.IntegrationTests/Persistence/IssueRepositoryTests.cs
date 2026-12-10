using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests.Persistence;

// Testar IssueRepository mot en riktig databas med seed-datan.
// Sorteringen och filtreringen görs av PostgreSQL, så det är bara mot en riktig databas de går att bevisa.
// Databasen delas med andra testklasser som kan lägga till egna problem. Därför kontrollerar testerna
// egenskaper hos listan (t.ex. "ingen rad är stängd") i stället för ett exakt antal rader.
[Collection(ApiCollection.Name)]
public class IssueRepositoryTests
{
    private readonly ApiFactory _factory;

    public IssueRepositoryTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // US-1.4, första kriteriet: återkommande problem visas först.
    [Fact]
    public async Task GetOpenByWorkplace_Ship_PutsRecurringIssueBeforeOlderIssue()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var shipId = await GetWorkplaceIdAsync(scope, WorkplaceType.Ship);

        // När: fartygets öppna problem hämtas.
        var list = await issues.GetOpenByWorkplaceAsync(shipId);

        // Så: hytt 7312 är återkommande och kommer före butiksproblemet, fast butiksproblemet är äldre.
        var cabin = list.Single(item => item.Location == "Hytt 7312");
        var shop = list.Single(item => item.Location == "Butik däck 7");
        Assert.True(cabin.IsRecurring);
        Assert.True(shop.CreatedAt < cabin.CreatedAt);
        Assert.True(list.ToList().IndexOf(cabin) < list.ToList().IndexOf(shop));

        // Så: hela listan följer regeln. Inget återkommande problem kommer efter ett som inte är det,
        // och inom varje grupp står det äldsta först.
        var expectedOrder = list
            .OrderByDescending(item => item.IsRecurring)
            .ThenBy(item => item.CreatedAt)
            .ToList();
        Assert.Equal(expectedOrder, list);
    }

    // US-1.4: raden har det som kortet i startvyn visar, med namn i stället för id-nummer.
    [Fact]
    public async Task GetOpenByWorkplace_Ship_ReturnsNamesOfCategoryAndCreator()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var shipId = await GetWorkplaceIdAsync(scope, WorkplaceType.Ship);

        var list = await issues.GetOpenByWorkplaceAsync(shipId);

        // Så: kategorin och den som loggade kommer med som text, och tiden är i UTC.
        var cabin = list.Single(item => item.Location == "Hytt 7312");
        Assert.Equal("Hytt", cabin.CategoryName);
        Assert.Equal("Ida", cabin.CreatedByName);
        Assert.Equal(DateTimeKind.Utc, cabin.CreatedAt.Kind);
    }

    // US-1.4, tredje kriteriet: ett stängt problem syns inte bland de öppna.
    [Fact]
    public async Task GetOpenByWorkplace_Ship_LeavesOutClosedIssues()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var shipId = await GetWorkplaceIdAsync(scope, WorkplaceType.Ship);

        var list = await issues.GetOpenByWorkplaceAsync(shipId);

        // Så: det stängda wifi-problemet saknas, och hytt 7312 finns bara en gång
        // fast det också finns ett stängt problem i samma hytt.
        Assert.DoesNotContain(list, item => item.Location == "Lounge däck 9");
        Assert.Single(list, item => item.Location == "Hytt 7312");

        // Så: ingen rad i listan hör till ett stängt problem. Vi slår upp varje id i databasen och kontrollerar.
        var ids = list.Select(item => item.Id).ToList();
        Assert.False(await db.Issues.AnyAsync(issue => ids.Contains(issue.Id) && issue.Status != IssueStatus.Open));
    }

    // US-5.2 och US-1.7: fartygets lista innehåller bara fartygets problem, och terminalens bara terminalens.
    [Fact]
    public async Task GetOpenByWorkplace_ShipAndTerminal_NeverMixIssues()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var shipId = await GetWorkplaceIdAsync(scope, WorkplaceType.Ship);
        var terminalId = await GetWorkplaceIdAsync(scope, WorkplaceType.Terminal);

        var shipList = await issues.GetOpenByWorkplaceAsync(shipId);
        var terminalList = await issues.GetOpenByWorkplaceAsync(terminalId);

        // Så: terminalens problem finns i terminalens lista men inte i fartygets, och tvärtom.
        Assert.Contains(terminalList, item => item.Location == "Incheckning fil 3");
        Assert.DoesNotContain(shipList, item => item.Location == "Incheckning fil 3");
        Assert.Contains(shipList, item => item.Location == "Café däck 8");
        Assert.DoesNotContain(terminalList, item => item.Location == "Café däck 8");

        // Så: inget problem finns i båda listorna.
        Assert.Empty(shipList.Select(item => item.Id).Intersect(terminalList.Select(item => item.Id)));
    }

    // En arbetsplats utan problem, eller ett id som inte finns, ger en tom lista och inget fel.
    [Fact]
    public async Task GetOpenByWorkplace_UnknownWorkplace_ReturnsEmptyList()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();

        var list = await issues.GetOpenByWorkplaceAsync(workplaceId: 999_999);

        Assert.Empty(list);
    }

    // Hjälpmetod: slår upp id för fartyget eller terminalen i seed-datan.
    // Id-numren delas ut av databasen, så testerna ska inte anta att fartyget har id 1.
    private static async Task<int> GetWorkplaceIdAsync(AsyncServiceScope scope, WorkplaceType type)
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Arbetsplatsen slås upp på sitt namn i seed-datan. Andra testklasser kan ha lagt till fler fartyg.
        var name = type == WorkplaceType.Ship ? "M/S Nordvåg" : "Terminal Göteborg";
        return await db.Workplaces.Where(workplace => workplace.Name == name).Select(workplace => workplace.Id).SingleAsync();
    }
}
