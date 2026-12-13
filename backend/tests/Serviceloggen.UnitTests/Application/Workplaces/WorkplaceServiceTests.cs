using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Workplaces;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.UnitTests.Application.Workplaces;

// Enhetstester för WorkplaceService. De körs utan databas, med en låtsasversion (fake)
// av IWorkplaceRepository längst ner i filen. Det som testas är vem som får ett svar
// och vilken arbetsplats som efterfrågas. Själva databasfrågan testas i integrationstesterna.
public class WorkplaceServiceTests
{
    private const int ShipId = 1;
    private static readonly DateTime Now = new(2026, 12, 9, 19, 0, 0, DateTimeKind.Utc);

    private readonly FakeWorkplaceRepository _workplaces = new();
    private readonly WorkplaceService _service;

    public WorkplaceServiceTests()
    {
        _workplaces.Add(new WorkplaceOverview(ShipId, "M/S Nordvåg", WorkplaceType.Ship, "Göteborg–Frederikshavn", OngoingDeparture: null));
        _service = new WorkplaceService(_workplaces, new WorkplaceAccess(_workplaces));
    }

    // US-5.1, första kriteriet: personal och skiftledare får sin egen arbetsplats, den som står i token.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task GetMyWorkplace_UserWithWorkplace_ReturnsThatWorkplace(UserRole role)
    {
        var user = new CurrentUser(Id: 7, role, WorkplaceId: ShipId);

        var overview = await _service.GetMyWorkplaceAsync(user, Now);

        // Så: svaret gäller fartyget, och repositoryt fick just användarens arbetsplats och den inskickade tiden.
        Assert.Equal("M/S Nordvåg", overview.Name);
        Assert.Equal((ShipId, Now), Assert.Single(_workplaces.Requests));
    }

    // Behörighetsmatrisen: ruttansvarig och admin har ingen arbetsplats och nekas. Databasen tillfrågas aldrig.
    [Theory]
    [InlineData(UserRole.RouteManager)]
    [InlineData(UserRole.Admin)]
    public async Task GetMyWorkplace_RoleWithoutWorkplace_Throws(UserRole role)
    {
        var user = new CurrentUser(Id: 9, role, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetMyWorkplaceAsync(user, Now));

        Assert.Empty(_workplaces.Requests);
    }

    // Rollen avgör, inte bara om det råkar stå en arbetsplats i token:
    // en admin nekas även om kontot skulle vara fel upplagt med en arbetsplats.
    [Fact]
    public async Task GetMyWorkplace_AdminWithWorkplaceInToken_StillThrows()
    {
        var user = new CurrentUser(Id: 9, UserRole.Admin, WorkplaceId: ShipId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetMyWorkplaceAsync(user, Now));

        Assert.Empty(_workplaces.Requests);
    }

    // En arbetsplats som inte finns i databasen är ett fel i datan, inte ett nej till användaren.
    // Då kastas ett vanligt fel, som felhanteringen gör om till 500.
    [Fact]
    public async Task GetMyWorkplace_WorkplaceMissingInDatabase_ThrowsUnexpectedError()
    {
        var user = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: 404);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.GetMyWorkplaceAsync(user, Now));
    }

    // US-5.2: personal och skiftledare får översikten för sin egen arbetsplats när de frågar med dess id.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task GetWorkplace_OwnWorkplace_ReturnsOverview(UserRole role)
    {
        var user = new CurrentUser(Id: 7, role, WorkplaceId: ShipId);

        var overview = await _service.GetWorkplaceAsync(user, ShipId, Now);

        Assert.Equal("M/S Nordvåg", overview.Name);
        Assert.Equal((ShipId, Now), Assert.Single(_workplaces.Requests));
    }

    // US-5.2 och MB-3: en annan arbetsplats nekas, och översikten hämtas aldrig.
    // Id 404 finns inte alls i faken, och ger samma nej som en arbetsplats som finns.
    [Theory]
    [InlineData(2)]
    [InlineData(404)]
    public async Task GetWorkplace_OtherWorkplace_ThrowsAndNeverFetchesOverview(int otherWorkplaceId)
    {
        _workplaces.Add(new WorkplaceOverview(2, "Terminal Göteborg", WorkplaceType.Terminal, "Göteborg–Frederikshavn", OngoingDeparture: null));
        var user = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetWorkplaceAsync(user, otherWorkplaceId, Now));

        Assert.Empty(_workplaces.Requests);
    }

    // US-5.2, andra kriteriet: ruttansvarig får översikten för en arbetsplats på sin rutt, men inte på någon annans.
    [Fact]
    public async Task GetWorkplace_RouteManager_OnlyForWorkplacesOnOwnRoutes()
    {
        // Givet: Sara (30) ansvarar för fartygets rutt. En annan ruttansvarig (31) gör det inte.
        _workplaces.ManagedPairs.Add((ShipId, 30));
        var sara = new CurrentUser(Id: 30, UserRole.RouteManager, WorkplaceId: null);
        var other = new CurrentUser(Id: 31, UserRole.RouteManager, WorkplaceId: null);

        var overview = await _service.GetWorkplaceAsync(sara, ShipId, Now);
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetWorkplaceAsync(other, ShipId, Now));

        // Så: Sara fick fartyget, och bara hennes fråga gick vidare till översikten.
        Assert.Equal("M/S Nordvåg", overview.Name);
        Assert.Single(_workplaces.Requests);
    }

    // #87, första kriteriet: admin får översikten för vilken arbetsplats som helst, här terminalen.
    // (Fram till beslut 92 sa det här testet att admin nekades, enligt Del A:s behörighetsmatris.)
    [Fact]
    public async Task GetWorkplace_Admin_ReturnsOverviewForAnyWorkplace()
    {
        _workplaces.Add(new WorkplaceOverview(2, "Terminal Göteborg", WorkplaceType.Terminal, "Göteborg–Frederikshavn", OngoingDeparture: null));
        var admin = new CurrentUser(Id: 9, UserRole.Admin, WorkplaceId: null);

        var overview = await _service.GetWorkplaceAsync(admin, 2, Now);

        Assert.Equal("Terminal Göteborg", overview.Name);
    }

    // #87: en arbetsplats som inte finns ger admin 403 som för alla andra, inte ett oväntat fel. Översikten hämtas aldrig.
    [Fact]
    public async Task GetWorkplace_AdminAndWorkplaceThatDoesNotExist_ThrowsAndNeverFetchesOverview()
    {
        var admin = new CurrentUser(Id: 9, UserRole.Admin, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetWorkplaceAsync(admin, 404, Now));

        Assert.Empty(_workplaces.Requests);
    }

    // US-5.2, andra kriteriet: ruttansvarig får arbetsplatserna på sina egna rutter, uppslagna på sitt eget id.
    [Fact]
    public async Task GetManagedWorkplaces_RouteManager_ReturnsWorkplacesForOwnUserId()
    {
        // Givet: Sara (användare 30) ansvarar för en rutt med ett fartyg. En annan ruttansvarig (31) har ett annat.
        _workplaces.AddManaged(30, new WorkplaceSummary(ShipId, "M/S Nordvåg", WorkplaceType.Ship, RouteId: 1, "Göteborg–Frederikshavn", OpenIssueCount: 3));
        _workplaces.AddManaged(31, new WorkplaceSummary(9, "M/S Testvik", WorkplaceType.Ship, RouteId: 2, "Testrutt Norra", OpenIssueCount: 1));
        var sara = new CurrentUser(Id: 30, UserRole.RouteManager, WorkplaceId: null);

        var list = await _service.GetManagedWorkplacesAsync(sara);

        // Så: hon får sitt fartyg och inte det andra, och frågan gällde hennes eget id.
        Assert.Equal("M/S Nordvåg", Assert.Single(list).Name);
        Assert.Equal(30, Assert.Single(_workplaces.ManagedRequests));
    }

    // En ruttansvarig som inte är kopplad till någon rutt får en tom lista, inget fel.
    [Fact]
    public async Task GetManagedWorkplaces_RouteManagerWithoutRoutes_ReturnsEmptyList()
    {
        var newManager = new CurrentUser(Id: 32, UserRole.RouteManager, WorkplaceId: null);

        Assert.Empty(await _service.GetManagedWorkplacesAsync(newManager));
    }

    // #87, första kriteriet: admin får alla arbetsplatser som finns, oavsett vem som ansvarar för rutten.
    // Admin står inte som ansvarig för någon rutt, och den frågan ställs aldrig.
    [Fact]
    public async Task GetManagedWorkplaces_Admin_ReturnsEveryWorkplace()
    {
        _workplaces.AddManaged(30, new WorkplaceSummary(ShipId, "M/S Nordvåg", WorkplaceType.Ship, RouteId: 1, "Göteborg–Frederikshavn", OpenIssueCount: 3));
        _workplaces.AddManaged(31, new WorkplaceSummary(9, "M/S Testvik", WorkplaceType.Ship, RouteId: 2, "Testrutt Norra", OpenIssueCount: 1));
        var admin = new CurrentUser(Id: 9, UserRole.Admin, WorkplaceId: null);

        var list = await _service.GetManagedWorkplacesAsync(admin);

        Assert.Equal(new[] { "M/S Nordvåg", "M/S Testvik" }, list.Select(workplace => workplace.Name));
        Assert.Equal(1, _workplaces.AllRequests);
        Assert.Empty(_workplaces.ManagedRequests);
    }

    // Behörighetsmatrisen: personal och skiftledare har en arbetsplats och ingen lista. De nekas, och databasen tillfrågas aldrig.
    // (Fram till beslut 92 stod admin också här.)
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task GetManagedWorkplaces_RoleWithOwnWorkplace_Throws(UserRole role)
    {
        // Användaren har samma id som en ruttansvarig med rutter i faken, för att visa att det är rollen som avgör.
        _workplaces.AddManaged(7, new WorkplaceSummary(ShipId, "M/S Nordvåg", WorkplaceType.Ship, RouteId: 1, "Göteborg–Frederikshavn", OpenIssueCount: 3));
        var user = new CurrentUser(Id: 7, role, WorkplaceId: ShipId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetManagedWorkplacesAsync(user));

        Assert.Empty(_workplaces.ManagedRequests);
        Assert.Equal(0, _workplaces.AllRequests);
    }

    // En ruttansvarig får aldrig hela listan, bara sina egna rutter.
    [Fact]
    public async Task GetManagedWorkplaces_RouteManager_NeverAsksForEveryWorkplace()
    {
        var sara = new CurrentUser(Id: 30, UserRole.RouteManager, WorkplaceId: null);

        await _service.GetManagedWorkplacesAsync(sara);

        Assert.Equal(0, _workplaces.AllRequests);
    }

    // Låtsasversion av IWorkplaceRepository. Den håller översikterna i minnet
    // och skriver upp varje fråga, med arbetsplats och tid.
    private class FakeWorkplaceRepository : IWorkplaceRepository
    {
        private readonly Dictionary<int, WorkplaceOverview> _overviews = new();

        public List<(int WorkplaceId, DateTime UtcNow)> Requests { get; } = new();

        public void Add(WorkplaceOverview overview)
        {
            _overviews[overview.Id] = overview;
        }

        public Task<WorkplaceOverview?> GetOverviewAsync(int workplaceId, DateTime utcNow)
        {
            Requests.Add((workplaceId, utcNow));

            // GetValueOrDefault lämnar null om arbetsplatsen inte finns i samlingen.
            return Task.FromResult(_overviews.GetValueOrDefault(workplaceId));
        }

        // En arbetsplats finns om testet har lagt in en översikt för den.
        public Task<bool> ExistsAsync(int workplaceId)
        {
            return Task.FromResult(_overviews.ContainsKey(workplaceId));
        }

        // Paren (arbetsplats, användare) där användaren ansvarar för arbetsplatsens rutt.
        public HashSet<(int WorkplaceId, int UserId)> ManagedPairs { get; } = new();

        public Task<bool> IsOnRouteManagedByAsync(int workplaceId, int userId)
        {
            return Task.FromResult(ManagedPairs.Contains((workplaceId, userId)));
        }

        // Arbetsplatserna per ruttansvarig, och en lista över vilka användare någon har frågat efter.
        private readonly Dictionary<int, List<WorkplaceSummary>> _managed = new();

        public List<int> ManagedRequests { get; } = new();

        public void AddManaged(int userId, WorkplaceSummary summary)
        {
            if (!_managed.ContainsKey(userId))
            {
                _managed[userId] = new List<WorkplaceSummary>();
            }

            _managed[userId].Add(summary);
        }

        public Task<IReadOnlyList<WorkplaceSummary>> GetManagedByAsync(int userId)
        {
            ManagedRequests.Add(userId);

            IReadOnlyList<WorkplaceSummary> result = _managed.TryGetValue(userId, out var items)
                ? items
                : new List<WorkplaceSummary>();

            return Task.FromResult(result);
        }

        // Hur många gånger någon har frågat efter alla arbetsplatser.
        public int AllRequests { get; private set; }

        // Alla arbetsplatser som testet har lagt in, oavsett vem som ansvarar för dem.
        public Task<IReadOnlyList<WorkplaceSummary>> GetAllAsync()
        {
            AllRequests++;

            IReadOnlyList<WorkplaceSummary> result = _managed.Values.SelectMany(items => items).ToList();
            return Task.FromResult(result);
        }
    }
}
