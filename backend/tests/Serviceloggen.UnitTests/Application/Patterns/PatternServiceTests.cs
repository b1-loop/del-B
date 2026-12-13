using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Patterns;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.UnitTests.Application.Patterns;

// Enhetstester för PatternService (US-3.2). De körs utan databas, med en låtsasversion (fake)
// av IPatternRepository längst ner i filen. Det som testas är vem som får ett svar och hur problemen räknas.
// Själva databasfrågorna testas i integrationstesterna.
public class PatternServiceTests
{
    private const int RouteId = 1;
    private const int OtherRouteId = 2;
    private const int ShipId = 10;
    private const int TerminalId = 11;
    private const int ForeignWorkplaceId = 20;

    // Sara är ruttansvarig för rutt 1. Robin är ruttansvarig för rutt 2.
    private static readonly CurrentUser Sara = new(Id: 30, UserRole.RouteManager, WorkplaceId: null);
    private static readonly CurrentUser Robin = new(Id: 31, UserRole.RouteManager, WorkplaceId: null);

    // Admin står inte som ansvarig för någon rutt och har ingen arbetsplats.
    private static readonly CurrentUser Admin = new(Id: 90, UserRole.Admin, WorkplaceId: null);
    private static readonly DateTime From = new(2026, 11, 10, 9, 0, 0, DateTimeKind.Utc);

    private readonly FakePatternRepository _patterns = new();
    private readonly PatternService _service;

    public PatternServiceTests()
    {
        _patterns.AddRoute(Sara.Id, new ManagedRoute(RouteId, "Göteborg–Frederikshavn", new List<RouteWorkplace>
        {
            new(ShipId, "M/S Nordvåg"),
            new(TerminalId, "Terminal Göteborg"),
        }));
        _patterns.AddRoute(Robin.Id, new ManagedRoute(OtherRouteId, "Annan rutt", new List<RouteWorkplace>
        {
            new(ForeignWorkplaceId, "M/S Annan"),
        }));
        _service = new PatternService(_patterns);
    }

    // Hjälpmetoder: ett loggat problem på fartyget eller i terminalen.
    private void AddOnShip(string category, string location) => _patterns.Issues.Add(new LoggedIssue(ShipId, "M/S Nordvåg", category, location));
    private void AddInTerminal(string category, string location) => _patterns.Issues.Add(new LoggedIssue(TerminalId, "Terminal Göteborg", category, location));

    // ---- Vad som räknas ----

    // US-3.2, första kriteriet: antal problem per kategori, flest först. Vid lika antal avgör namnet.
    [Fact]
    public async Task GetRoutePatterns_CountsIssuesPerCategory_MostFirst()
    {
        AddOnShip("Wifi", "Lounge");
        AddOnShip("Hytt", "Hytt 1");
        AddOnShip("Hytt", "Hytt 2");
        AddInTerminal("Hytt", "Vilrum");
        AddInTerminal("Skyltning", "Gate B");

        var patterns = await _service.GetRoutePatternsAsync(Sara, RouteId, workplaceId: null, From);

        Assert.Equal(
            new[] { new CategoryCount("Hytt", 3), new CategoryCount("Skyltning", 1), new CategoryCount("Wifi", 1) },
            patterns.PerCategory);
        Assert.Equal(5, patterns.TotalIssues);
    }

    // Hjälpmetod: listan för en arbetsplats ur svaret. Single kastar om arbetsplatsen saknas eller finns två gånger.
    private static IReadOnlyList<RecurringLocation> RecurringAt(RoutePatterns patterns, int workplaceId)
    {
        return patterns.RecurringPerWorkplace.Single(workplace => workplace.WorkplaceId == workplaceId).Locations;
    }

    // US-3.2, första och tredje kriteriet: varje arbetsplats har en egen lista, flest först, med antal.
    // Fartyget och terminalen blandas inte. En plats som bara har loggats en gång är inte med.
    [Fact]
    public async Task GetRoutePatterns_GivesEachWorkplaceItsOwnList_MostFirst()
    {
        AddOnShip("Hytt", "Hytt 5120");
        AddOnShip("Hytt", "Hytt 5120");
        AddOnShip("Hytt", "Hytt 7312");
        AddOnShip("Hytt", "Hytt 7312");
        AddOnShip("Hytt", "Hytt 7312");
        AddInTerminal("Skyltning", "Gate B");
        AddInTerminal("Skyltning", "Gate B");
        AddOnShip("Wifi", "Lounge");

        var patterns = await _service.GetRoutePatternsAsync(Sara, RouteId, workplaceId: null, From);

        // Så: en lista per arbetsplats, i ruttens ordning, med arbetsplatsens namn.
        Assert.Equal(new[] { (ShipId, "M/S Nordvåg"), (TerminalId, "Terminal Göteborg") },
            patterns.RecurringPerWorkplace.Select(workplace => (workplace.WorkplaceId, workplace.WorkplaceName)));

        Assert.Equal(new[] { new RecurringLocation("Hytt 7312", "Hytt", 3), new RecurringLocation("Hytt 5120", "Hytt", 2) }, RecurringAt(patterns, ShipId));
        Assert.Equal(new[] { new RecurringLocation("Gate B", "Skyltning", 2) }, RecurringAt(patterns, TerminalId));
    }

    // Skälet till rättningen (S4): ett fartyg med många återkommande problem får inte tränga undan ett annat.
    // Fartyget har sex platser som alla har loggats oftare än terminalens enda. Med en gemensam topp fem
    // hade terminalens problem inte synts alls. Nu står det kvar i terminalens lista.
    [Fact]
    public async Task GetRoutePatterns_BusyShip_DoesNotPushTheTerminalOutOfItsOwnList()
    {
        for (var number = 1; number <= 6; number++)
        {
            AddOnShip("Hytt", $"Hytt {number}");
            AddOnShip("Hytt", $"Hytt {number}");
            AddOnShip("Hytt", $"Hytt {number}");
        }

        AddInTerminal("Skyltning", "Gate B");
        AddInTerminal("Skyltning", "Gate B");

        var patterns = await _service.GetRoutePatternsAsync(Sara, RouteId, workplaceId: null, From);

        Assert.Equal(5, RecurringAt(patterns, ShipId).Count);
        Assert.Equal(new[] { new RecurringLocation("Gate B", "Skyltning", 2) }, RecurringAt(patterns, TerminalId));
    }

    // Samma plats med annan stavning räknas ihop, enligt domänens regel. Den senaste stavningen visas.
    [Fact]
    public async Task GetRoutePatterns_SameLocationWithOtherCaseAndSpaces_IsCountedTogether()
    {
        AddOnShip("Hytt", "Hytt 7312");
        AddOnShip("Hytt", "hytt  7312");

        var patterns = await _service.GetRoutePatternsAsync(Sara, RouteId, workplaceId: null, From);

        var location = Assert.Single(RecurringAt(patterns, ShipId));
        Assert.Equal(2, location.Count);
        Assert.Equal("hytt  7312", location.Location);
    }

    // Samma text är inte samma plats om kategorin eller arbetsplatsen skiljer sig.
    // Här finns "Plats 1" tre gånger, men aldrig två gånger i samma kategori på samma arbetsplats.
    [Fact]
    public async Task GetRoutePatterns_SameTextInOtherCategoryOrWorkplace_IsNotTheSameLocation()
    {
        AddOnShip("Hytt", "Plats 1");
        AddOnShip("Wifi", "Plats 1");
        AddInTerminal("Hytt", "Plats 1");

        var patterns = await _service.GetRoutePatternsAsync(Sara, RouteId, workplaceId: null, From);

        Assert.Empty(RecurringAt(patterns, ShipId));
        Assert.Empty(RecurringAt(patterns, TerminalId));
    }

    // Samma hytt med samma fel på två arbetsplatser är två rader, en i varje lista.
    [Fact]
    public async Task GetRoutePatterns_SameLocationOnTwoWorkplaces_AppearsInBothLists()
    {
        AddOnShip("Hytt", "Rum 1");
        AddOnShip("Hytt", "Rum 1");
        AddInTerminal("Hytt", "Rum 1");
        AddInTerminal("Hytt", "Rum 1");
        AddInTerminal("Hytt", "Rum 1");

        var patterns = await _service.GetRoutePatternsAsync(Sara, RouteId, workplaceId: null, From);

        Assert.Equal(new[] { new RecurringLocation("Rum 1", "Hytt", 2) }, RecurringAt(patterns, ShipId));
        Assert.Equal(new[] { new RecurringLocation("Rum 1", "Hytt", 3) }, RecurringAt(patterns, TerminalId));
    }

    // US-3.2, andra kriteriet: har ett fartyg fler än fem återkommande problem visas bara de fem vanligaste.
    // Här har sju platser loggats två gånger var, och en åttonde tre gånger. Den åttonde står först,
    // och bland dem med lika antal avgör platsens namn.
    [Fact]
    public async Task GetRoutePatterns_MoreThanFiveOnOneWorkplace_ReturnsTheFiveMostLoggedForThatWorkplace()
    {
        for (var number = 1; number <= 7; number++)
        {
            AddOnShip("Hytt", $"Hytt {number}");
            AddOnShip("Hytt", $"Hytt {number}");
        }

        AddOnShip("Hytt", "Hytt 99");
        AddOnShip("Hytt", "Hytt 99");
        AddOnShip("Hytt", "Hytt 99");

        var patterns = await _service.GetRoutePatternsAsync(Sara, RouteId, workplaceId: null, From);

        Assert.Equal(new[] { "Hytt 99", "Hytt 1", "Hytt 2", "Hytt 3", "Hytt 4" }, RecurringAt(patterns, ShipId).Select(location => location.Location));
        Assert.Equal(new[] { 3, 2, 2, 2, 2 }, RecurringAt(patterns, ShipId).Select(location => location.Count));
    }

    // US-3.2, andra kriteriet: en arbetsplats utan återkommande problem finns ändå med, med en tom lista,
    // så att vyn kan skriva att den inte har några. Här har bara fartyget något.
    [Fact]
    public async Task GetRoutePatterns_WorkplaceWithoutRecurring_IsStillListedWithAnEmptyList()
    {
        AddOnShip("Hytt", "Hytt 7312");
        AddOnShip("Hytt", "Hytt 7312");
        AddInTerminal("Skyltning", "Gate B");

        var patterns = await _service.GetRoutePatternsAsync(Sara, RouteId, workplaceId: null, From);

        Assert.Equal(2, patterns.RecurringPerWorkplace.Count);
        Assert.Single(RecurringAt(patterns, ShipId));
        Assert.Empty(RecurringAt(patterns, TerminalId));
    }

    // US-3.2, femte kriteriet: med filtret på terminalen finns bara terminalens lista i svaret.
    [Fact]
    public async Task GetRoutePatterns_FilteredToOneWorkplace_ReturnsOnlyThatWorkplacesList()
    {
        AddInTerminal("Skyltning", "Gate B");
        AddInTerminal("Skyltning", "Gate B");

        var patterns = await _service.GetRoutePatternsAsync(Sara, RouteId, TerminalId, From);

        var only = Assert.Single(patterns.RecurringPerWorkplace);
        Assert.Equal(TerminalId, only.WorkplaceId);
        Assert.Equal("Terminal Göteborg", only.WorkplaceName);
        Assert.Equal(new[] { new RecurringLocation("Gate B", "Skyltning", 2) }, only.Locations);
    }

    // US-3.2, sjätte kriteriet (tjänstens del): inga problem under perioden ger ett svar med nollor och tomma listor,
    // inte ett fel. Ruttens namn och arbetsplatser finns ändå med, så att vyn kan rita rubriken och filtret.
    [Fact]
    public async Task GetRoutePatterns_NoIssuesInThePeriod_ReturnsEmptyListsWithRouteAndWorkplaces()
    {
        var patterns = await _service.GetRoutePatternsAsync(Sara, RouteId, workplaceId: null, From);

        Assert.Equal(0, patterns.TotalIssues);
        Assert.Empty(patterns.PerCategory);
        Assert.Equal(2, patterns.RecurringPerWorkplace.Count);
        Assert.All(patterns.RecurringPerWorkplace, workplace => Assert.Empty(workplace.Locations));
        Assert.Equal("Göteborg–Frederikshavn", patterns.RouteName);
        Assert.Equal(new[] { "M/S Nordvåg", "Terminal Göteborg" }, patterns.Workplaces.Select(workplace => workplace.Name));
    }
    // Perioden och filtret skickas vidare till databasfrågan som de är (US-3.2, andra kriteriet).
    // Listan över arbetsplatser är ändå hela ruttens, så att filtret går att byta.
    [Fact]
    public async Task GetRoutePatterns_WithWorkplaceAndPeriod_PassesThemOnAndStillListsAllWorkplaces()
    {
        var patterns = await _service.GetRoutePatternsAsync(Sara, RouteId, TerminalId, From);

        Assert.Equal((RouteId, (int?)TerminalId, (DateTime?)From), Assert.Single(_patterns.IssueRequests));
        Assert.Equal(2, patterns.Workplaces.Count);
    }

    // ---- Vem som får se mönstren (behörighetsmatrisen, MB-3) ----

    // Personal och skiftledare på ruttens fartyg får inte se mönster.
    // Rollen står i token, så databasen tillfrågas aldrig. (Fram till beslut 92 stod admin också här.)
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task GetRoutePatterns_StaffAndShiftLeader_ThrowWithoutAskingTheDatabase(UserRole role)
    {
        var user = new CurrentUser(Id: Sara.Id, role, WorkplaceId: ShipId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetRoutePatternsAsync(user, RouteId, workplaceId: null, From));

        Assert.Empty(_patterns.RouteRequests);
        Assert.Empty(_patterns.AnyRouteRequests);
        Assert.Empty(_patterns.IssueRequests);
    }

    // #87 (beslut 92): admin får se mönstren för alla rutter, utan att stå som ansvarig för någon.
    [Theory]
    [InlineData(RouteId, "Göteborg–Frederikshavn")]
    [InlineData(OtherRouteId, "Annan rutt")]
    public async Task GetRoutePatterns_Admin_GetsPatternsForAnyRoute(int routeId, string expectedName)
    {
        var patterns = await _service.GetRoutePatternsAsync(Admin, routeId, workplaceId: null, From);

        Assert.Equal(expectedName, patterns.RouteName);
        Assert.Equal(routeId, Assert.Single(_patterns.AnyRouteRequests));
        Assert.Empty(_patterns.RouteRequests);
    }

    // #87: en rutt som inte finns ger admin samma nej som alla andra, och inga problem hämtas.
    // Filtret får också bara peka på en arbetsplats på rutten, för admin som för ruttansvarig.
    [Theory]
    [InlineData(999, null)]
    [InlineData(RouteId, ForeignWorkplaceId)]
    public async Task GetRoutePatterns_AdminWithMissingRouteOrWorkplaceOnAnotherRoute_ThrowsWithoutFetchingIssues(int routeId, int? workplaceId)
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetRoutePatternsAsync(Admin, routeId, workplaceId, From));

        Assert.Empty(_patterns.IssueRequests);
    }

    // En ruttansvarig går aldrig admins väg: frågan om en rutt oavsett ansvarig ställs inte för henne.
    [Fact]
    public async Task GetRoutePatterns_RouteManager_NeverAsksForARouteRegardlessOfManager()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetRoutePatternsAsync(Sara, OtherRouteId, workplaceId: null, From));

        Assert.Empty(_patterns.AnyRouteRequests);
    }

    // En ruttansvarig får inte se en annan rutts mönster. Rollen räcker inte, kopplingen till rutten krävs.
    // Inga problem hämtas.
    [Fact]
    public async Task GetRoutePatterns_RouteManagerOfAnotherRoute_ThrowsWithoutFetchingIssues()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetRoutePatternsAsync(Robin, RouteId, workplaceId: null, From));

        Assert.Empty(_patterns.IssueRequests);
    }

    // En rutt som inte finns ger samma fel med samma text som någon annans rutt.
    [Fact]
    public async Task GetRoutePatterns_RouteThatDoesNotExist_ThrowsSameErrorAsSomeoneElsesRoute()
    {
        var missing = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetRoutePatternsAsync(Sara, 999, workplaceId: null, From));
        var notMine = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetRoutePatternsAsync(Sara, OtherRouteId, workplaceId: null, From));

        Assert.Equal(notMine.Message, missing.Message);
    }

    // MB-3: Sara byter id i filtret till en arbetsplats på Robins rutt. Hon nekas, med samma text, och inga problem hämtas.
    // Detsamma gäller en arbetsplats som inte finns.
    [Theory]
    [InlineData(ForeignWorkplaceId)]
    [InlineData(999)]
    public async Task GetRoutePatterns_WorkplaceThatIsNotOnTheRoute_ThrowsWithoutFetchingIssues(int workplaceId)
    {
        var notOnRoute = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetRoutePatternsAsync(Sara, RouteId, workplaceId, From));
        var notMine = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetRoutePatternsAsync(Sara, OtherRouteId, workplaceId: null, From));

        Assert.Equal(notMine.Message, notOnRoute.Message);
        Assert.Empty(_patterns.IssueRequests);
    }

    // Låtsasversion av IPatternRepository. Den håller rutter och problem i minnet och skriver upp varje fråga.
    // Problemen filtreras inte här: vad perioden och filtret gör med frågan bevisas av integrationstesterna.
    private class FakePatternRepository : IPatternRepository
    {
        // Rutterna, med ansvarig användare som nyckel tillsammans med ruttens id.
        private readonly Dictionary<(int RouteId, int UserId), ManagedRoute> _routes = new();

        public List<(int RouteId, int UserId)> RouteRequests { get; } = new();

        public void AddRoute(int userId, ManagedRoute route)
        {
            _routes[(route.Id, userId)] = route;
        }

        public Task<ManagedRoute?> GetRouteManagedByAsync(int routeId, int userId)
        {
            RouteRequests.Add((routeId, userId));

            // Finns inte paret (rutt, användare) blir svaret null, precis som i det riktiga repositoryt.
            return Task.FromResult(_routes.GetValueOrDefault((routeId, userId)));
        }

        // Frågorna efter en rutt oavsett ansvarig. Bara admin ska ge upphov till sådana.
        public List<int> AnyRouteRequests { get; } = new();

        public Task<ManagedRoute?> GetRouteAsync(int routeId)
        {
            AnyRouteRequests.Add(routeId);

            // Rutten finns om någon ansvarar för den i faken. Vem det är spelar ingen roll här.
            return Task.FromResult(_routes.Where(pair => pair.Key.RouteId == routeId).Select(pair => pair.Value).FirstOrDefault());
        }

        // Problemen som frågan lämnar tillbaka, i den ordning testet lade in dem (äldst först).
        public List<LoggedIssue> Issues { get; } = new();

        public List<(int RouteId, int? WorkplaceId, DateTime? FromUtc)> IssueRequests { get; } = new();

        public Task<IReadOnlyList<LoggedIssue>> GetLoggedOnRouteAsync(int routeId, int? workplaceId, DateTime? fromUtc)
        {
            IssueRequests.Add((routeId, workplaceId, fromUtc));

            return Task.FromResult<IReadOnlyList<LoggedIssue>>(Issues);
        }
    }
}
