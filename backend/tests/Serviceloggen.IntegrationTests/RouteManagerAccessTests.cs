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

// Testar US-5.2, andra kriteriet, genom hela kedjan: en ruttansvarig ser alla arbetsplatser på sina rutter
// och ingen annans. Seed-datan har bara en rutt, och med en enda rutt går det inte att visa att någon nekas.
// Klassen skapar därför en andra rutt med ett eget fartyg, en egen ruttansvarig och ett eget problem.
// Namnen är tydligt påhittade ("Testrutt Norra", "M/S Testvik") och börjar på 71 för kontona.
// IAsyncLifetime gör att xUnit kör InitializeAsync före varje test i klassen.
[Collection(ApiCollection.Name)]
public class RouteManagerAccessTests : IAsyncLifetime
{
    private const string OtherRouteName = "Testrutt Norra";
    private const string OtherManagerNumber = "7101";
    private const string OtherStaffNumber = "7102";

    private readonly ApiFactory _factory;

    // Id för fartyget på den andra rutten. Sätts i InitializeAsync.
    private int _otherShipId;

    public RouteManagerAccessTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar den andra rutten om den inte redan finns. Databasen delas mellan testerna,
    // så det första testet i klassen skapar den och de övriga hittar den.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var existingRouteId = await db.Routes
            .Where(route => route.Name == OtherRouteName)
            .Select(route => (int?)route.Id)
            .SingleOrDefaultAsync();

        if (existingRouteId is not null)
        {
            _otherShipId = await db.Workplaces
                .Where(workplace => workplace.RouteId == existingRouteId)
                .Select(workplace => workplace.Id)
                .SingleAsync();
            return;
        }

        // Rutten sparas först, eftersom fartyget behöver dess id. Sedan fartyget, eftersom kontona behöver dess id.
        var route = new Route(OtherRouteName);
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testvik");
        db.Workplaces.Add(ship);
        await db.SaveChangesAsync();

        // Två konton med samma testlösenord som seed-kontona: en ruttansvarig och en personal på fartyget.
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var manager = new User(OtherManagerNumber, "Testa", UserRole.RouteManager, workplaceId: null, hasher.Hash(ApiFactory.TestPassword));
        var staff = new User(OtherStaffNumber, "Teste", UserRole.Staff, ship.Id, hasher.Hash(ApiFactory.TestPassword));
        db.Users.AddRange(manager, staff);
        await db.SaveChangesAsync();

        // Kopplingen som testerna handlar om, och ett öppet problem på fartyget att försöka läsa.
        var categoryId = await db.Categories.Where(category => category.Name == "Hytt").Select(category => category.Id).SingleAsync();
        db.RouteManagers.Add(new RouteManager(route.Id, manager.Id));
        db.Issues.Add(new Issue(ship.Id, departureId: null, categoryId, staff.Id, "Testhytt 1", "Lampan blinkar.", severity: IssueSeverity.Medium, DateTime.UtcNow.AddHours(-1)));
        await db.SaveChangesAsync();

        _otherShipId = ship.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // US-5.2, andra kriteriet: Sara, ruttansvarig för Göteborg–Frederikshavn, ser både fartyget och terminalen på sin rutt.
    [Fact]
    public async Task GetOpenIssues_RouteManager_SeesEveryWorkplaceOnOwnRoute()
    {
        var sara = await _factory.CreateClientForAsync("3001");
        var shipId = await GetOwnWorkplaceIdAsync("1001");
        var terminalId = await GetOwnWorkplaceIdAsync("2001");

        var shipResponse = await sara.GetAsync($"/api/workplaces/{shipId}/issues");
        var terminalResponse = await sara.GetAsync($"/api/workplaces/{terminalId}/issues");

        Assert.Equal(HttpStatusCode.OK, shipResponse.StatusCode);
        Assert.Contains("Hytt 7312", await shipResponse.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, terminalResponse.StatusCode);
        Assert.Contains("Incheckning fil 3", await terminalResponse.Content.ReadAsStringAsync());
    }

    // US-5.2 och MB-3: Sara byter id till fartyget på en rutt som inte är hennes och nekas med 403.
    [Fact]
    public async Task GetOpenIssues_RouteManager_IsDeniedOnAnotherRoute()
    {
        var sara = await _factory.CreateClientForAsync("3001");

        var response = await sara.GetAsync($"/api/workplaces/{_otherShipId}/issues");

        // Så: 403, och problemet på det andra fartyget finns inte i svaret.
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("Testhytt", await response.Content.ReadAsStringAsync());
    }

    // Samma regel åt andra hållet: den andra ruttansvariga ser sitt fartyg men inte M/S Nordvåg.
    [Fact]
    public async Task GetOpenIssues_OtherRouteManager_SeesOwnRouteButNotTheSeedRoute()
    {
        var other = await _factory.CreateClientForAsync(OtherManagerNumber);
        var nordvagId = await GetOwnWorkplaceIdAsync("1001");

        var own = await other.GetAsync($"/api/workplaces/{_otherShipId}/issues");
        var foreign = await other.GetAsync($"/api/workplaces/{nordvagId}/issues");

        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Contains("Testhytt 1", await own.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.DoesNotContain("Hytt 7312", await foreign.Content.ReadAsStringAsync());
    }

    // Personalen på det andra fartyget ser sitt eget fartyg men inte M/S Nordvåg (US-5.2, första kriteriet).
    [Fact]
    public async Task GetOpenIssues_StaffOnOtherShip_SeesOnlyOwnShip()
    {
        var staff = await _factory.CreateClientForAsync(OtherStaffNumber);
        var nordvagId = await GetOwnWorkplaceIdAsync("1001");

        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync($"/api/workplaces/{_otherShipId}/issues")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync($"/api/workplaces/{nordvagId}/issues")).StatusCode);
    }

    // US-5.2, andra kriteriet: Saras lista innehåller arbetsplatserna på hennes rutt och inga andra.
    [Fact]
    public async Task GetManagedWorkplaces_RouteManager_ListsOnlyWorkplacesOnOwnRoutes()
    {
        var sara = await _factory.CreateClientForAsync("3001");

        var response = await sara.GetAsync("/api/me/workplaces");

        // Så: fartyget står före terminalen, båda hör till Göteborg–Frederikshavn, och typen kommer som text.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var workplaces = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.Equal(new[] { "M/S Nordvåg", "Terminal Göteborg" }, workplaces.Select(w => w.GetProperty("name").GetString()));
        Assert.Equal(new[] { "Ship", "Terminal" }, workplaces.Select(w => w.GetProperty("type").GetString()));
        Assert.All(workplaces, w => Assert.Equal("Göteborg–Frederikshavn", w.GetProperty("routeName").GetString()));

        // Så: fartyget på den andra rutten finns inte med.
        Assert.DoesNotContain("M/S Testvik", await response.Content.ReadAsStringAsync());
    }

    // Antalet öppna problem på raden stämmer med listan som samma användare får för arbetsplatsen.
    [Fact]
    public async Task GetManagedWorkplaces_RouteManager_CountMatchesTheOpenIssuesList()
    {
        var sara = await _factory.CreateClientForAsync("3001");

        var workplaces = (await sara.GetFromJsonAsync<JsonElement>("/api/me/workplaces")).EnumerateArray().ToList();

        foreach (var workplace in workplaces)
        {
            var id = workplace.GetProperty("id").GetInt32();
            var issues = await sara.GetFromJsonAsync<JsonElement>($"/api/workplaces/{id}/issues");

            // De stängda problemen i seed-datan räknas alltså inte, och antalet är större än noll på båda.
            Assert.Equal(issues.GetArrayLength(), workplace.GetProperty("openIssueCount").GetInt32());
            Assert.True(issues.GetArrayLength() > 0);
        }
    }

    // Den andra ruttansvariga får sitt fartyg, med dess enda öppna problem, och inget från Göteborg–Frederikshavn.
    [Fact]
    public async Task GetManagedWorkplaces_OtherRouteManager_ListsOnlyTheOtherRoute()
    {
        var other = await _factory.CreateClientForAsync(OtherManagerNumber);

        var workplaces = (await other.GetFromJsonAsync<JsonElement>("/api/me/workplaces")).EnumerateArray().ToList();

        var ship = Assert.Single(workplaces);
        Assert.Equal("M/S Testvik", ship.GetProperty("name").GetString());
        Assert.Equal(_otherShipId, ship.GetProperty("id").GetInt32());
        Assert.Equal(1, ship.GetProperty("openIssueCount").GetInt32());
    }

    // Behörighetsmatrisen: personal och skiftledare har en egen arbetsplats och ingen lista. De får 403, utan token 401.
    // Admin stod också här fram till #87 (beslut 92). Admins lista bevisas i AdminReadAccessTests.
    [Theory]
    [InlineData("1001")]
    [InlineData("1002")]
    public async Task GetManagedWorkplaces_OtherRole_Returns403(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.GetAsync("/api/me/workplaces");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("Nordvåg", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task GetManagedWorkplaces_WithoutToken_Returns401()
    {
        var response = await _factory.CreateClient().GetAsync("/api/me/workplaces");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // GET /api/workplaces/{id}: personal får översikten för sin egen arbetsplats,
    // och svaret är detsamma som från GET /api/me/workplace.
    [Fact]
    public async Task GetWorkplace_StaffOnOwnShip_ReturnsSameOverviewAsMyWorkplace()
    {
        var ida = await _factory.CreateClientForAsync("1001");
        var shipId = await GetOwnWorkplaceIdAsync("1001");

        var byId = await ida.GetFromJsonAsync<JsonElement>($"/api/workplaces/{shipId}");
        var mine = await ida.GetFromJsonAsync<JsonElement>("/api/me/workplace");

        Assert.Equal("M/S Nordvåg", byId.GetProperty("name").GetString());
        Assert.Equal("Ship", byId.GetProperty("type").GetString());
        Assert.Equal("Göteborg–Frederikshavn", byId.GetProperty("routeName").GetString());
        Assert.Equal(mine.GetProperty("id").GetInt32(), byId.GetProperty("id").GetInt32());
        Assert.Equal(mine.GetProperty("ongoingDeparture").ValueKind, byId.GetProperty("ongoingDeparture").ValueKind);
    }

    // US-5.2, andra kriteriet: Sara får översikten för både fartyget och terminalen på sin rutt.
    [Fact]
    public async Task GetWorkplace_RouteManager_ReturnsOverviewForWorkplacesOnOwnRoute()
    {
        var sara = await _factory.CreateClientForAsync("3001");
        var shipId = await GetOwnWorkplaceIdAsync("1001");
        var terminalId = await GetOwnWorkplaceIdAsync("2001");

        var ship = await sara.GetFromJsonAsync<JsonElement>($"/api/workplaces/{shipId}");
        var terminal = await sara.GetFromJsonAsync<JsonElement>($"/api/workplaces/{terminalId}");

        Assert.Equal("M/S Nordvåg", ship.GetProperty("name").GetString());
        Assert.Equal("Terminal Göteborg", terminal.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, terminal.GetProperty("ongoingDeparture").ValueKind);
    }

    // US-5.2 och MB-3: översikten nekas på samma sätt som problemen, och namnet på arbetsplatsen läcker inte.
    // Raderna är: vem som frågar, vems arbetsplats det gäller, och ett namn som inte får finnas i svaret.
    // Raden för admin togs bort i #87 (beslut 92): admin får nu läsa alla arbetsplatser.
    [Theory]
    [InlineData("1001", "2001", "Terminal Göteborg")] // Ida på fartyget frågar efter terminalen.
    [InlineData("2001", "1001", "Nordvåg")] // Omar i terminalen frågar efter fartyget.

    [InlineData(OtherManagerNumber, "1001", "Nordvåg")] // Ruttansvarig för en annan rutt.
    [InlineData("3001", OtherStaffNumber, "Testvik")] // Sara frågar efter fartyget på den andra rutten.
    public async Task GetWorkplace_NotAllowed_Returns403WithoutTheName(string asker, string ownerOfWorkplace, string forbiddenName)
    {
        var client = await _factory.CreateClientForAsync(asker);
        var workplaceId = await GetOwnWorkplaceIdAsync(ownerOfWorkplace);

        var response = await client.GetAsync($"/api/workplaces/{workplaceId}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(forbiddenName, await response.Content.ReadAsStringAsync());
    }

    // En arbetsplats som inte finns ger 403 och inte 404, och utan token blir det 401.
    [Fact]
    public async Task GetWorkplace_UnknownIdOrNoToken_Returns403And401()
    {
        var sara = await _factory.CreateClientForAsync("3001");

        Assert.Equal(HttpStatusCode.Forbidden, (await sara.GetAsync("/api/workplaces/999999")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync($"/api/workplaces/{_otherShipId}")).StatusCode);
    }

    // Själva databasfrågan bakom regeln, provad direkt mot repositoryt.
    [Fact]
    public async Task IsOnRouteManagedBy_AnswersPerRouteAndUser()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var workplaces = scope.ServiceProvider.GetRequiredService<IWorkplaceRepository>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var saraId = await db.Users.Where(user => user.EmployeeNumber == "3001").Select(user => user.Id).SingleAsync();
        var idaId = await db.Users.Where(user => user.EmployeeNumber == "1001").Select(user => user.Id).SingleAsync();
        var nordvagId = await db.Workplaces.Where(workplace => workplace.Name == "M/S Nordvåg").Select(workplace => workplace.Id).SingleAsync();
        var terminalId = await db.Workplaces.Where(workplace => workplace.Name == "Terminal Göteborg").Select(workplace => workplace.Id).SingleAsync();

        // Sara ansvarar för rutten med M/S Nordvåg och Terminal Göteborg, men inte för den andra rutten.
        Assert.True(await workplaces.IsOnRouteManagedByAsync(nordvagId, saraId));
        Assert.True(await workplaces.IsOnRouteManagedByAsync(terminalId, saraId));
        Assert.False(await workplaces.IsOnRouteManagedByAsync(_otherShipId, saraId));

        // Ida arbetar på M/S Nordvåg men ansvarar inte för någon rutt.
        Assert.False(await workplaces.IsOnRouteManagedByAsync(nordvagId, idaId));

        // En arbetsplats som inte finns ger samma svar som en annans rutt.
        Assert.False(await workplaces.IsOnRouteManagedByAsync(999_999, saraId));
    }

    // Hjälpmetod: frågar API:t vilken arbetsplats ett testkonto hör till.
    private async Task<int> GetOwnWorkplaceIdAsync(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        return me.GetProperty("workplaceId").GetInt32();
    }
}
