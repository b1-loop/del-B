using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Metrics;
using Serviceloggen.Application.Patterns;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.UnitTests.Application.Metrics;

// Enhetstester för MetricsService. De körs utan databas, med låtsasversioner (fakes) av de två kontrakten längst ner i filen.
// Det som testas är vem som får ett svar, och att ingenting hämtas åt den som inte får.
// Själva uträkningen testas i MetricsCalculatorTests, och databasfrågorna i integrationstesterna.
public class MetricsServiceTests
{
    private const int RouteId = 1;
    private const int OtherRouteId = 2;

    // Sara är ruttansvarig för rutt 1. Robin är ruttansvarig för rutt 2.
    private static readonly CurrentUser Sara = new(Id: 30, UserRole.RouteManager, WorkplaceId: null);
    private static readonly CurrentUser Robin = new(Id: 31, UserRole.RouteManager, WorkplaceId: null);

    // Admin står inte som ansvarig för någon rutt och har ingen arbetsplats.
    private static readonly CurrentUser Admin = new(Id: 90, UserRole.Admin, WorkplaceId: null);
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    private readonly FakeRoutes _routes = new();
    private readonly FakeMetricsRepository _metrics = new();
    private readonly MetricsService _service;

    public MetricsServiceTests()
    {
        _routes.AddRoute(Sara.Id, new ManagedRoute(RouteId, "Göteborg–Frederikshavn", new List<RouteWorkplace>()));
        _routes.AddRoute(Robin.Id, new ManagedRoute(OtherRouteId, "Annan rutt", new List<RouteWorkplace>()));
        _service = new MetricsService(_routes, _metrics);
    }

    // ---- Den som får se ----

    // Ruttens ansvariga får båda mätvärdena, räknade på ruttens rader.
    [Fact]
    public async Task GetRouteMetrics_RouteManagerOfTheRoute_GetsBothMetrics()
    {
        _metrics.Issues.Add(new MeasuredIssue(Now.AddDays(-3), IsRecurring: true));
        _metrics.Issues.Add(new MeasuredIssue(Now.AddDays(-2), IsRecurring: false));
        _metrics.Handovers.Add(new MeasuredHandover(Now.AddHours(-5), Now.AddHours(-5).AddMinutes(10)));

        var metrics = await _service.GetRouteMetricsAsync(Sara, RouteId, Now);

        Assert.Equal(RouteId, metrics.RouteId);
        Assert.Equal("Göteborg–Frederikshavn", metrics.RouteName);
        Assert.Equal(new[] { new MonthlyRecurrence(2026, 12, TotalIssues: 2, RecurringIssues: 1, Percent: 50) }, metrics.RecurringPerMonth);
        Assert.Equal(new HandoverPunctuality(Counted: 1, InTime: 1, Percent: 100, StillWithinTime: 0, TargetPercent: 90), metrics.Handovers);
    }

    // Raderna hämtas för just den rutt som frågan gäller.
    [Fact]
    public async Task GetRouteMetrics_FetchesRowsForTheRequestedRoute()
    {
        await _service.GetRouteMetricsAsync(Robin, OtherRouteId, Now);

        Assert.Equal(new[] { OtherRouteId }, _metrics.IssueRequests);
        Assert.Equal(new[] { OtherRouteId }, _metrics.HandoverRequests);
    }

    // Klockan som skickas in är den som avgör om en okvitterad överlämning fortfarande kan hinna.
    [Fact]
    public async Task GetRouteMetrics_UsesTheGivenTime()
    {
        _metrics.Handovers.Add(new MeasuredHandover(Now.AddMinutes(-20), AcknowledgedAtUtc: null));

        var stillWaiting = await _service.GetRouteMetricsAsync(Sara, RouteId, Now);
        var timeIsUp = await _service.GetRouteMetricsAsync(Sara, RouteId, Now.AddMinutes(15));

        Assert.Equal(1, stillWaiting.Handovers.StillWithinTime);
        Assert.Equal(0, timeIsUp.Handovers.Percent);
    }

    // En rutt utan problem och överlämningar ger ett tomt svar, inte ett fel.
    [Fact]
    public async Task GetRouteMetrics_RouteWithoutData_GivesEmptyMetrics()
    {
        var metrics = await _service.GetRouteMetricsAsync(Sara, RouteId, Now);

        Assert.Empty(metrics.RecurringPerMonth);
        Assert.Null(metrics.Handovers.Percent);
    }

    // ---- Det som ska nekas (behörighetsmatrisen, MB-3) ----

    // #87 (beslut 92): admin får mätvärdena för alla rutter, utan att stå som ansvarig för någon.
    [Theory]
    [InlineData(RouteId, "Göteborg–Frederikshavn")]
    [InlineData(OtherRouteId, "Annan rutt")]
    public async Task GetRouteMetrics_Admin_GetsMetricsForAnyRoute(int routeId, string expectedName)
    {
        var metrics = await _service.GetRouteMetricsAsync(Admin, routeId, Now);

        Assert.Equal(expectedName, metrics.RouteName);
        Assert.Equal(routeId, Assert.Single(_metrics.IssueRequests));
        Assert.Empty(_routes.Requests);
    }

    // #87: en rutt som inte finns ger admin samma nej som alla andra, och inga rader hämtas.
    [Fact]
    public async Task GetRouteMetrics_AdminAndRouteThatDoesNotExist_IsForbiddenAndNothingIsFetched()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetRouteMetricsAsync(Admin, routeId: 999, Now));

        Assert.Empty(_metrics.IssueRequests);
        Assert.Empty(_metrics.HandoverRequests);
    }

    // Personal och skiftledare får aldrig se mätvärden, och databasen tillfrågas inte ens.
    // (Fram till beslut 92 stod admin också här.)
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task GetRouteMetrics_StaffAndShiftLeader_AreForbiddenWithoutAskingTheDatabase(UserRole role)
    {
        // Samma id som Sara, för att visa att det är rollen som stoppar och inte id:t.
        var user = new CurrentUser(Sara.Id, role, WorkplaceId: 10);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetRouteMetricsAsync(user, RouteId, Now));

        Assert.Empty(_routes.Requests);
        Assert.Empty(_routes.AnyRouteRequests);
        Assert.Empty(_metrics.IssueRequests);
        Assert.Empty(_metrics.HandoverRequests);
    }

    // En ruttansvarig får inte se en annan rutts mätvärden, och inga rader hämtas.
    [Fact]
    public async Task GetRouteMetrics_RouteManagerOfAnotherRoute_IsForbiddenAndNothingIsFetched()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetRouteMetricsAsync(Robin, RouteId, Now));

        Assert.Equal(new[] { (RouteId, Robin.Id) }, _routes.Requests);
        Assert.Empty(_metrics.IssueRequests);
        Assert.Empty(_metrics.HandoverRequests);
    }

    // En rutt som inte finns ger exakt samma svar som en rutt som är någon annans,
    // så att svaret inte avslöjar vilka rutter som finns (MB-3).
    [Fact]
    public async Task GetRouteMetrics_RouteThatDoesNotExist_GivesTheSameAnswerAsSomeoneElsesRoute()
    {
        var missing = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetRouteMetricsAsync(Sara, routeId: 999, Now));
        var someoneElses = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetRouteMetricsAsync(Sara, OtherRouteId, Now));

        Assert.Equal(someoneElses.Message, missing.Message);
        Assert.Empty(_metrics.IssueRequests);
    }

    // Låtsasversion av IPatternRepository. MetricsService använder bara frågan om vem som ansvarar för rutten.
    private class FakeRoutes : IPatternRepository
    {
        private readonly Dictionary<(int RouteId, int UserId), ManagedRoute> _routes = new();

        public List<(int RouteId, int UserId)> Requests { get; } = new();

        public void AddRoute(int userId, ManagedRoute route)
        {
            _routes[(route.Id, userId)] = route;
        }

        public Task<ManagedRoute?> GetRouteManagedByAsync(int routeId, int userId)
        {
            Requests.Add((routeId, userId));

            // Finns inte paret (rutt, användare) blir svaret null, precis som i det riktiga repositoryt.
            return Task.FromResult(_routes.GetValueOrDefault((routeId, userId)));
        }

        // Frågorna efter en rutt oavsett ansvarig. Bara admin ska ge upphov till sådana.
        public List<int> AnyRouteRequests { get; } = new();

        public Task<ManagedRoute?> GetRouteAsync(int routeId)
        {
            AnyRouteRequests.Add(routeId);
            return Task.FromResult(_routes.Where(pair => pair.Key.RouteId == routeId).Select(pair => pair.Value).FirstOrDefault());
        }

        // Mätvärdena ska aldrig läsa mönstervyns problem. Görs det ändå blir testet rött.
        public Task<IReadOnlyList<LoggedIssue>> GetLoggedOnRouteAsync(int routeId, int? workplaceId, DateTime? fromUtc)
        {
            throw new NotSupportedException("MetricsService ska inte hämta mönstervyns problem.");
        }
    }

    // Låtsasversion av IMetricsRepository. Den håller rader i minnet och skriver upp varje fråga.
    // Raderna filtreras inte här: att frågan bara ger ruttens rader bevisas av integrationstesterna.
    private class FakeMetricsRepository : IMetricsRepository
    {
        public List<MeasuredIssue> Issues { get; } = new();
        public List<MeasuredHandover> Handovers { get; } = new();
        public List<int> IssueRequests { get; } = new();
        public List<int> HandoverRequests { get; } = new();

        public Task<IReadOnlyList<MeasuredIssue>> GetIssuesOnRouteAsync(int routeId)
        {
            IssueRequests.Add(routeId);

            return Task.FromResult<IReadOnlyList<MeasuredIssue>>(Issues);
        }

        public Task<IReadOnlyList<MeasuredHandover>> GetHandoversOnRouteAsync(int routeId)
        {
            HandoverRequests.Add(routeId);

            return Task.FromResult<IReadOnlyList<MeasuredHandover>>(Handovers);
        }
    }
}
