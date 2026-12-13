using FluentValidation;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Categories;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Issues;
using Serviceloggen.Application.Workplaces;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.UnitTests.Application.Issues;

// Enhetstester för IssueService. De körs utan databas: kontraktet IIssueRepository ersätts
// av en låtsasversion (fake) längst ner i filen. Det som testas här är behörighetsregeln,
// alltså vem som får se vilken arbetsplats. Sorteringen testas mot en riktig databas i IssueRepositoryTests.
public class IssueServiceTests
{
    // Påhittade id-nummer för de två arbetsplatserna.
    private const int ShipId = 1;
    private const int TerminalId = 2;

    // Den ruttansvariga Saras påhittade användar-id.
    private const int SaraId = 30;

    private readonly FakeIssueRepository _issues = new();
    private readonly FakeWorkplaceRepository _workplaces = new();
    private readonly FakeCategoryRepository _categories = new();
    private readonly FakeShiftRepository _shifts = new();
    private readonly IssueService _service;

    // xUnit skapar en ny instans av testklassen för varje test, så varje test börjar med
    // ett problem på fartyget och ett i terminalen.
    public IssueServiceTests()
    {
        _issues.Add(ShipId, new OpenIssueItem(10, "Hytt 7312", "Hytt", "Ida", DateTime.UtcNow, IsRecurring: true, IssueSeverity.High));
        _issues.Add(TerminalId, new OpenIssueItem(20, "Incheckning fil 3", "Skyltning", "Omar", DateTime.UtcNow, IsRecurring: false, IssueSeverity.Low));
        // Den riktiga behörighetsregeln (WorkplaceAccess) används, med en fake bara för databasen under den.
        // Testerna här bevisar därför regeln och att IssueService verkligen frågar den.
        // Validatorn är också den riktiga. Den har inga beroenden och behöver ingen fake.
        _service = new IssueService(_issues, new WorkplaceAccess(_workplaces), _workplaces, _categories, new LogIssueRequestValidator(), _shifts, new CorrectIssueRequestValidator());
    }

    // US-1.4 och US-5.2: personal och skiftledare får listan för sin egen arbetsplats.
    // [Theory] kör samma test en gång per [InlineData]-rad, med radens värden som parametrar.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task GetOpenIssues_OwnWorkplace_ReturnsTheWorkplaceIssues(UserRole role)
    {
        // Givet: en användare som arbetar på fartyget.
        var user = new CurrentUser(Id: 7, role, WorkplaceId: ShipId);

        // När: hen ber om fartygets öppna problem.
        var list = await _service.GetOpenIssuesAsync(user, ShipId);

        // Så: hen får fartygets problem, och bara det.
        var item = Assert.Single(list);
        Assert.Equal("Hytt 7312", item.Location);
    }

    // US-5.2 och MB-3: den som arbetar på fartyget får inte se terminalens problem,
    // även om hen byter id i anropet. Databasen tillfrågas aldrig.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task GetOpenIssues_OtherWorkplace_ThrowsAndNeverAsksTheDatabase(UserRole role)
    {
        // Givet: en användare som arbetar på fartyget.
        var user = new CurrentUser(Id: 7, role, WorkplaceId: ShipId);

        // När och Så: hen ber om terminalens problem och nekas.
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(user, TerminalId));

        // Så: repositoryt anropades aldrig. Kontrollen gjordes före frågan, inte efter.
        Assert.Empty(_issues.RequestedWorkplaceIds);
    }

    // US-1.7, andra kriteriet, åt andra hållet: terminalpersonal får inte se fartygets problem.
    [Fact]
    public async Task GetOpenIssues_TerminalStaffAsksForShip_Throws()
    {
        var omar = new CurrentUser(Id: 8, UserRole.Staff, WorkplaceId: TerminalId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(omar, ShipId));

        Assert.Empty(_issues.RequestedWorkplaceIds);
    }

    // MB-3: en arbetsplats som inte finns ger samma nej som en annans arbetsplats,
    // så att svaret inte avslöjar vilka arbetsplatser som finns.
    [Fact]
    public async Task GetOpenIssues_WorkplaceThatDoesNotExist_ThrowsSameErrorAsOtherWorkplace()
    {
        var user = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        var unknown = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(user, 999));
        var other = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(user, TerminalId));

        Assert.Equal(other.Message, unknown.Message);
    }

    // #87, första kriteriet: admin ser de öppna problemen på alla arbetsplatser, både fartyg och terminal.
    // Admin har ingen arbetsplats i token och ingen rutt. Det enda som slås upp är att arbetsplatsen finns.
    // (Fram till beslut 92 sa det här testet att admin nekades, enligt Del A:s behörighetsmatris.)
    [Theory]
    [InlineData(ShipId, "Hytt 7312")]
    [InlineData(TerminalId, "Incheckning fil 3")]
    public async Task GetOpenIssues_Admin_ReturnsIssuesForEveryWorkplace(int workplaceId, string expectedLocation)
    {
        var admin = new CurrentUser(Id: 9, UserRole.Admin, WorkplaceId: null);

        var list = await _service.GetOpenIssuesAsync(admin, workplaceId);

        Assert.Equal(expectedLocation, Assert.Single(list).Location);
        Assert.Equal(workplaceId, Assert.Single(_workplaces.ExistsChecks));
        Assert.Empty(_workplaces.RouteChecks);
    }

    // #87: en arbetsplats som inte finns ger admin samma nej som alla andra får, och problemen hämtas aldrig.
    [Fact]
    public async Task GetOpenIssues_AdminAndWorkplaceThatDoesNotExist_ThrowsAndNeverFetchesIssues()
    {
        var admin = new CurrentUser(Id: 9, UserRole.Admin, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(admin, 404));

        Assert.Empty(_issues.RequestedWorkplaceIds);
    }

    // US-5.2, andra kriteriet: ruttansvarig ser alla arbetsplatser på sina rutter, både fartyg och terminal.
    [Theory]
    [InlineData(ShipId, "Hytt 7312")]
    [InlineData(TerminalId, "Incheckning fil 3")]
    public async Task GetOpenIssues_RouteManagerOfTheRoute_ReturnsIssuesForEveryWorkplaceOnIt(int workplaceId, string expectedLocation)
    {
        // Givet: Sara (användare 30) ansvarar för rutten som både fartyget och terminalen ligger på.
        _workplaces.AddManagedWorkplace(workplaceId: ShipId, userId: SaraId);
        _workplaces.AddManagedWorkplace(workplaceId: TerminalId, userId: SaraId);
        var sara = new CurrentUser(SaraId, UserRole.RouteManager, WorkplaceId: null);

        var list = await _service.GetOpenIssuesAsync(sara, workplaceId);

        Assert.Equal(expectedLocation, Assert.Single(list).Location);
    }

    // US-5.2 och MB-3: en ruttansvarig för en annan rutt nekas, och problemen hämtas aldrig.
    [Fact]
    public async Task GetOpenIssues_RouteManagerOfAnotherRoute_ThrowsAndNeverFetchesIssues()
    {
        // Givet: Sara ansvarar för fartygets rutt. En annan ruttansvarig (användare 31) gör det inte.
        _workplaces.AddManagedWorkplace(workplaceId: ShipId, userId: SaraId);
        var other = new CurrentUser(Id: 31, UserRole.RouteManager, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(other, ShipId));

        Assert.Empty(_issues.RequestedWorkplaceIds);
    }

    // Kopplingen i databasen räcker inte ensam: rollen måste också vara ruttansvarig.
    // En personal som av misstag står som ansvarig för en rutt får inte se andra arbetsplatser på den.
    [Fact]
    public async Task GetOpenIssues_StaffWhoIsListedAsRouteManager_StillSeesOnlyOwnWorkplace()
    {
        // Givet: Ida (användare 7) arbetar på fartyget men står felaktigt som ansvarig för terminalens rutt.
        _workplaces.AddManagedWorkplace(workplaceId: TerminalId, userId: 7);
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(ida, TerminalId));

        // Så: kopplingen slogs aldrig upp, och inga problem hämtades.
        Assert.Empty(_workplaces.RouteChecks);
        Assert.Empty(_issues.RequestedWorkplaceIds);
    }

    // Personalens kontroll behöver ingen databas: arbetsplatsen står i token.
    [Fact]
    public async Task GetOpenIssues_StaffOnOwnWorkplace_NeverLooksUpRoutes()
    {
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        await _service.GetOpenIssuesAsync(ida, ShipId);

        Assert.Empty(_workplaces.RouteChecks);
    }

    // En personal vars konto saknar arbetsplats (ska inte finnas, men kontot kan vara fel upplagt)
    // får inte se någon arbetsplats alls.
    [Fact]
    public async Task GetOpenIssues_StaffWithoutWorkplace_Throws()
    {
        var user = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(user, ShipId));
    }

    // ---- GetIssueAsync: ett enskilt problem (MB-3) ----

    // Påhittade id-nummer för ett problem på fartyget och ett i terminalen.
    private const int ShipIssueId = 100;
    private const int TerminalIssueId = 200;

    // Hjälpmetod: lägger in de två problemen i låtsas-repositoryt.
    private void AddOneIssuePerWorkplace()
    {
        _issues.AddDetails(CreateDetails(ShipIssueId, ShipId, "M/S Nordvåg", "Hytt 7312"));
        _issues.AddDetails(CreateDetails(TerminalIssueId, TerminalId, "Terminal Göteborg", "Incheckning fil 3"));
    }

    // Hjälpmetod: bygger ett problem med en rad i historiken. Bara id, arbetsplats och plats spelar roll i testerna.
    private static IssueDetails CreateDetails(int id, int workplaceId, string workplaceName, string location, bool isRecurring = false)
    {
        var loggedAt = DetailsLoggedAt;
        var history = new List<IssueHistoryItem>
        {
            new(IssueEventType.Created, IssueStatus.Open, Comment: null, "Ida", loggedAt),
        };

        return new IssueDetails(id, workplaceId, workplaceName, location, CabinCategoryId, "Hytt", "Beskrivning", IssueStatus.Open, IssueSeverity.Medium,
            isRecurring, "Ida", loggedAt, Version: 1, history);
    }

    // När problemen som CreateDetails bygger loggades.
    private static readonly DateTime DetailsLoggedAt = new(2026, 12, 9, 18, 10, 0, DateTimeKind.Utc);

    // ---- Hur många gånger ett återkommande problem har loggats (US-3.1, tredje kriteriet) ----

    // Hjälpmetod: lägger in ett återkommande problem i hytt 7312 på fartyget, och raden i databasen som är problemet självt.
    private void AddRecurringShipIssue()
    {
        _issues.AddDetails(CreateDetails(ShipIssueId, ShipId, "M/S Nordvåg", "Hytt 7312", isRecurring: true));
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7312", DetailsLoggedAt);
    }

    // Två tidigare problem på samma plats inom 30 dagar, plus problemet självt, ger "3 gånger".
    // Det ena är skrivet med små bokstäver och två mellanslag, och räknas ändå som samma plats.
    [Fact]
    public async Task GetIssue_RecurringIssue_CountsItselfAndEarlierIssuesAtTheSameLocation()
    {
        AddRecurringShipIssue();
        _issues.AddEarlier(ShipId, CabinCategoryId, "hytt  7312", DetailsLoggedAt.AddDays(-12));
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7312", DetailsLoggedAt.AddDays(-25));

        var issue = await _service.GetIssueAsync(IdaOnShip, ShipIssueId, Now);

        Assert.Equal(3, issue.TimesLogged);
    }

    // Andra hytter i samma kategori räknas inte, och inte heller samma plats i en annan kategori eller på en annan arbetsplats.
    [Fact]
    public async Task GetIssue_RecurringIssue_DoesNotCountOtherLocationsCategoriesOrWorkplaces()
    {
        AddRecurringShipIssue();
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7312", DetailsLoggedAt.AddDays(-3));
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7313", DetailsLoggedAt.AddDays(-3));
        _issues.AddEarlier(ShipId, CabinCategoryId + 1, "Hytt 7312", DetailsLoggedAt.AddDays(-3));
        _issues.AddEarlier(TerminalId, CabinCategoryId, "Hytt 7312", DetailsLoggedAt.AddDays(-3));

        var issue = await _service.GetIssueAsync(IdaOnShip, ShipIssueId, Now);

        Assert.Equal(2, issue.TimesLogged);
    }

    // Fönstret är 30 dagar bakåt från när problemet loggades. Exakt 30 dagar räknas, 31 dagar gör det inte.
    // Det som loggades senare räknas inte heller: talet säger hur läget var när det här problemet kom.
    [Fact]
    public async Task GetIssue_RecurringIssue_CountsOnlyTheThirtyDaysBeforeItWasLogged()
    {
        AddRecurringShipIssue();
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7312", DetailsLoggedAt.AddDays(-30));
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7312", DetailsLoggedAt.AddDays(-31));
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7312", DetailsLoggedAt.AddMinutes(1));

        var issue = await _service.GetIssueAsync(IdaOnShip, ShipIssueId, Now);

        Assert.Equal(2, issue.TimesLogged);
        var request = Assert.Single(_issues.BetweenRequests);
        Assert.Equal((ShipId, CabinCategoryId, DetailsLoggedAt.AddDays(-30), DetailsLoggedAt), request);
    }

    // Ett problem som inte är återkommande har loggats en gång, och ingen fråga om tidigare platser ställs.
    [Fact]
    public async Task GetIssue_IssueThatIsNotRecurring_HasBeenLoggedOnceAndAsksNothing()
    {
        AddOneIssuePerWorkplace();

        var issue = await _service.GetIssueAsync(IdaOnShip, ShipIssueId, Now);

        Assert.Equal(1, issue.TimesLogged);
        Assert.Empty(_issues.BetweenRequests);
    }

    // MB-3: den som inte får se problemet nekas innan antalet räknas. Ingen fråga om tidigare platser ställs.
    [Fact]
    public async Task GetIssue_RecurringIssueOnOtherWorkplace_ThrowsBeforeCounting()
    {
        AddRecurringShipIssue();
        var terminalStaff = new CurrentUser(Id: 9, UserRole.Staff, WorkplaceId: TerminalId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetIssueAsync(terminalStaff, ShipIssueId, Now));

        Assert.Empty(_issues.BetweenRequests);
    }

    // Personal och skiftledare får läsa ett problem på sin egen arbetsplats, med historiken.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task GetIssue_IssueOnOwnWorkplace_ReturnsItWithHistory(UserRole role)
    {
        AddOneIssuePerWorkplace();
        var user = new CurrentUser(Id: 7, role, WorkplaceId: ShipId);

        var issue = await _service.GetIssueAsync(user, ShipIssueId, Now);

        Assert.Equal("Hytt 7312", issue.Location);
        Assert.Single(issue.History);
    }

    // MB-3, första kriteriet: den som arbetar på fartyget byter id i anropet till ett problem i terminalen och nekas.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task GetIssue_IssueOnOtherWorkplace_Throws(UserRole role)
    {
        AddOneIssuePerWorkplace();
        var user = new CurrentUser(Id: 7, role, WorkplaceId: ShipId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetIssueAsync(user, TerminalIssueId, Now));
    }

    // MB-3 åt andra hållet: terminalpersonal får inte läsa ett problem på fartyget.
    [Fact]
    public async Task GetIssue_TerminalStaffAsksForShipIssue_Throws()
    {
        AddOneIssuePerWorkplace();
        var omar = new CurrentUser(Id: 8, UserRole.Staff, WorkplaceId: TerminalId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetIssueAsync(omar, ShipIssueId, Now));
    }

    // Beslut 35: ett problem som inte finns ger exakt samma nej som ett problem på en annan arbetsplats,
    // så att det inte går att ta reda på vilka id-nummer som används.
    [Fact]
    public async Task GetIssue_IssueThatDoesNotExist_ThrowsSameErrorAsOtherWorkplace()
    {
        AddOneIssuePerWorkplace();
        var user = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        var unknown = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetIssueAsync(user, 999, Now));
        var other = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetIssueAsync(user, TerminalIssueId, Now));

        Assert.Equal(other.Message, unknown.Message);
    }

    // Felmeddelandet får inte innehålla något ur problemet som nekades, t.ex. platsen eller arbetsplatsens namn.
    [Fact]
    public async Task GetIssue_IssueOnOtherWorkplace_ErrorRevealsNothingAboutTheIssue()
    {
        AddOneIssuePerWorkplace();
        var user = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        var error = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetIssueAsync(user, TerminalIssueId, Now));

        Assert.DoesNotContain("Incheckning", error.Message);
        Assert.DoesNotContain("Terminal", error.Message);
    }

    // #87, första kriteriet: admin läser ett problem med historik på vilken arbetsplats som helst.
    // Problemet är öppet, men admin får inte rätta det, så CanCorrect är false och appen visar ingen knapp.
    // (Fram till beslut 92 sa det här testet att admin nekades.)
    [Theory]
    [InlineData(ShipIssueId, "Hytt 7312")]
    [InlineData(TerminalIssueId, "Incheckning fil 3")]
    public async Task GetIssue_Admin_ReturnsIssueOnAnyWorkplaceButCannotCorrectIt(int issueId, string expectedLocation)
    {
        AddOneIssuePerWorkplace();
        var admin = new CurrentUser(Id: 9, UserRole.Admin, WorkplaceId: null);

        var issue = await _service.GetIssueAsync(admin, issueId, Now);

        Assert.Equal(expectedLocation, issue.Location);
        Assert.NotEmpty(issue.History);
        Assert.False(issue.CanCorrect);
    }

    // Ruttansvarig läser problem på alla arbetsplatser på sin rutt.
    [Theory]
    [InlineData(ShipIssueId, "Hytt 7312")]
    [InlineData(TerminalIssueId, "Incheckning fil 3")]
    public async Task GetIssue_RouteManagerOfTheRoute_ReturnsIssue(int issueId, string expectedLocation)
    {
        AddOneIssuePerWorkplace();
        _workplaces.AddManagedWorkplace(workplaceId: ShipId, userId: SaraId);
        _workplaces.AddManagedWorkplace(workplaceId: TerminalId, userId: SaraId);
        var sara = new CurrentUser(SaraId, UserRole.RouteManager, WorkplaceId: null);

        var issue = await _service.GetIssueAsync(sara, issueId, Now);

        Assert.Equal(expectedLocation, issue.Location);
    }

    // En ruttansvarig för en annan rutt nekas. Kontrollen gjordes mot problemets arbetsplats, inte mot något annat.
    [Fact]
    public async Task GetIssue_RouteManagerOfAnotherRoute_ThrowsAfterCheckingTheIssuesWorkplace()
    {
        AddOneIssuePerWorkplace();
        _workplaces.AddManagedWorkplace(workplaceId: ShipId, userId: SaraId);
        var other = new CurrentUser(Id: 31, UserRole.RouteManager, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetIssueAsync(other, TerminalIssueId, Now));

        // Så: frågan som ställdes gällde terminalen (problemets arbetsplats) och den här användaren.
        Assert.Equal((TerminalId, 31), Assert.Single(_workplaces.RouteChecks));
    }

    // ---- LogIssueAsync: logga ett nytt problem (US-1.1, US-1.7, MB-3) ----

    // Påhittade id-nummer: kategorin Hytt, och avgången som pågår på fartyget.
    private const int CabinCategoryId = 1;
    private const int OngoingDepartureId = 500;

    // En fast tid, så att testerna kan kontrollera exakt vilken tid som sparades.
    private static readonly DateTime Now = new(2026, 12, 10, 18, 10, 0, DateTimeKind.Utc);

    // Ett komplett anrop, som i första kriteriet i US-1.1.
    private static readonly LogIssueRequest ValidRequest = new(CabinCategoryId, "Hytt 7312", "Låset går inte att låsa.", IssueSeverity.Medium);

    // Hjälpmetod: lägger in fartyget med en pågående avgång och terminalen utan.
    private void AddShipAtSeaAndTerminal()
    {
        var departure = new OngoingDeparture(OngoingDepartureId, Now.AddHours(-1), Now.AddHours(13), "abcd2345");
        _workplaces.AddOverview(new WorkplaceOverview(ShipId, "M/S Nordvåg", WorkplaceType.Ship, "Göteborg–Frederikshavn", departure));
        _workplaces.AddOverview(new WorkplaceOverview(TerminalId, "Terminal Göteborg", WorkplaceType.Terminal, "Göteborg–Frederikshavn", OngoingDeparture: null));
    }

    // US-1.1, första kriteriet: problemet sparas med status Öppen, fartyget, den pågående avgången, tiden och den som loggade.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task LogIssue_OnOwnShipAtSea_SavesOpenIssueWithDepartureTimeAndUser(UserRole role)
    {
        AddShipAtSeaAndTerminal();
        var user = new CurrentUser(Id: 7, role, WorkplaceId: ShipId);

        await _service.LogIssueAsync(user, ShipId, ValidRequest, Now);

        var saved = Assert.Single(_issues.Added);
        Assert.Equal(IssueStatus.Open, saved.Status);
        Assert.Equal(ShipId, saved.WorkplaceId);
        Assert.Equal(OngoingDepartureId, saved.DepartureId);
        Assert.Equal(CabinCategoryId, saved.CategoryId);
        Assert.Equal("Hytt 7312", saved.Location);
        Assert.Equal("Låset går inte att låsa.", saved.Description);
        Assert.Equal(Now, saved.CreatedAt);
        Assert.Equal(7, saved.CreatedById);

        // Så: historiken börjar med "Skapad", gjord av samma person vid samma tid.
        var created = Assert.Single(saved.Events);
        Assert.Equal(IssueEventType.Created, created.Type);
        Assert.Equal(7, created.UserId);
        Assert.Equal(Now, created.At);

        // Så: den pågående avgången slogs upp med samma tid som problemet fick.
        Assert.Equal((ShipId, Now), Assert.Single(_workplaces.OverviewRequests));
    }

    // US-1.7, första kriteriet: ett problem i terminalen kopplas till terminalen och inte till någon avgång.
    [Fact]
    public async Task LogIssue_InTerminal_SavesIssueWithoutDeparture()
    {
        AddShipAtSeaAndTerminal();
        var omar = new CurrentUser(Id: 8, UserRole.Staff, WorkplaceId: TerminalId);

        await _service.LogIssueAsync(omar, TerminalId, new LogIssueRequest(CabinCategoryId, "Incheckning fil 3", "Skylten är felvänd.", IssueSeverity.Medium), Now);

        var saved = Assert.Single(_issues.Added);
        Assert.Equal(TerminalId, saved.WorkplaceId);
        Assert.Null(saved.DepartureId);
    }

    // Ett fartyg som ligger i hamn har ingen pågående avgång. Problemet sparas ändå, på fartyget.
    [Fact]
    public async Task LogIssue_OnShipInPort_SavesIssueWithoutDeparture()
    {
        _workplaces.AddOverview(new WorkplaceOverview(ShipId, "M/S Nordvåg", WorkplaceType.Ship, "Göteborg–Frederikshavn", OngoingDeparture: null));
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        await _service.LogIssueAsync(ida, ShipId, ValidRequest, Now);

        var saved = Assert.Single(_issues.Added);
        Assert.Equal(ShipId, saved.WorkplaceId);
        Assert.Null(saved.DepartureId);
    }

    // MB-3, andra kriteriet: den som arbetar på fartyget försöker logga i terminalen. Det nekas och inget sparas.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task LogIssue_OnOtherWorkplace_ThrowsAndSavesNothing(UserRole role)
    {
        AddShipAtSeaAndTerminal();
        var user = new CurrentUser(Id: 7, role, WorkplaceId: ShipId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.LogIssueAsync(user, TerminalId, ValidRequest, Now));

        Assert.Empty(_issues.Added);
    }

    // US-5.2, andra kriteriet: ruttansvarig ser arbetsplatserna på sin rutt men kan inte ändra något.
    [Fact]
    public async Task LogIssue_RouteManagerOnOwnRoute_ThrowsAndSavesNothing()
    {
        AddShipAtSeaAndTerminal();
        _workplaces.AddManagedWorkplace(workplaceId: ShipId, userId: SaraId);
        var sara = new CurrentUser(SaraId, UserRole.RouteManager, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.LogIssueAsync(sara, ShipId, ValidRequest, Now));

        Assert.Empty(_issues.Added);
    }

    // Behörighetsmatrisen: admin loggar inga problem.
    [Fact]
    public async Task LogIssue_Admin_ThrowsAndSavesNothing()
    {
        AddShipAtSeaAndTerminal();
        var admin = new CurrentUser(Id: 9, UserRole.Admin, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.LogIssueAsync(admin, ShipId, ValidRequest, Now));

        Assert.Empty(_issues.Added);
    }

    // Behörigheten avgörs före valideringen: den som inte får logga får veta det, inte vilka fält som saknas.
    [Fact]
    public async Task LogIssue_RouteManagerWithEmptyRequest_GetsForbiddenAndNotValidationErrors()
    {
        AddShipAtSeaAndTerminal();
        var sara = new CurrentUser(SaraId, UserRole.RouteManager, WorkplaceId: null);
        var empty = new LogIssueRequest(CategoryId: null, Location: null, Description: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.LogIssueAsync(sara, ShipId, empty, Now));
    }

    // US-1.1, andra kriteriet: saknas kategori, plats, beskrivning och svårighetsgrad sparas inget, och felet säger alla fyra.
    [Fact]
    public async Task LogIssue_EmptyRequest_ThrowsWithAllFourFieldsAndSavesNothing()
    {
        AddShipAtSeaAndTerminal();
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);
        var empty = new LogIssueRequest(CategoryId: null, Location: " ", Description: "");

        var error = await Assert.ThrowsAsync<ValidationException>(() => _service.LogIssueAsync(ida, ShipId, empty, Now));

        var fields = error.Errors.Select(failure => failure.PropertyName).ToList();
        Assert.Equal(new[] { "CategoryId", "Location", "Description", "Severity" }, fields);
        Assert.Empty(_issues.Added);

        // Så: ingen fråga ställdes om avgången. Valideringen stoppade anropet före det.
        Assert.Empty(_workplaces.OverviewRequests);
    }

    // US-1.1, första kriteriet: problemet sparas med den svårighetsgrad som användaren valde (S3).
    // Alla tre nivåerna provas, så att tjänsten inte kan skicka samma nivå varje gång.
    [Theory]
    [InlineData(IssueSeverity.Low)]
    [InlineData(IssueSeverity.Medium)]
    [InlineData(IssueSeverity.High)]
    public async Task LogIssue_WithSeverity_SavesTheChosenLevel(IssueSeverity severity)
    {
        AddShipAtSeaAndTerminal();
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        await _service.LogIssueAsync(ida, ShipId, ValidRequest with { Severity = severity }, Now);

        var saved = Assert.Single(_issues.Added);
        Assert.Equal(severity, saved.Severity);
    }

    // US-1.1, andra kriteriet: saknas bara svårighetsgraden sparas inget, och felet pekar ut just den.
    // null är ett anrop utan fältet. 7 är ett tal som inte är någon nivå.
    [Theory]
    [InlineData(null)]
    [InlineData(7)]
    public async Task LogIssue_MissingOrUnknownSeverity_ThrowsAndSavesNothing(int? value)
    {
        AddShipAtSeaAndTerminal();
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);
        var request = ValidRequest with { Severity = (IssueSeverity?)value };

        var error = await Assert.ThrowsAsync<ValidationException>(() => _service.LogIssueAsync(ida, ShipId, request, Now));

        var failure = Assert.Single(error.Errors);
        Assert.Equal("Severity", failure.PropertyName);
        Assert.Equal("Välj svårighetsgrad: Låg, Medel eller Hög.", failure.ErrorMessage);
        Assert.Empty(_issues.Added);
    }

    // Ett kategori-id som inte finns ger ett begripligt fel, och inget sparas.
    [Fact]
    public async Task LogIssue_CategoryThatDoesNotExist_ThrowsAndSavesNothing()
    {
        AddShipAtSeaAndTerminal();
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);
        var request = ValidRequest with { CategoryId = 999 };

        var error = await Assert.ThrowsAsync<DomainException>(() => _service.LogIssueAsync(ida, ShipId, request, Now));

        Assert.Contains("kategori", error.Message);
        Assert.Empty(_issues.Added);
    }

    // Platsen och beskrivningen sparas utan mellanslag i kanterna. Det gör Issue, inte tjänsten.
    [Fact]
    public async Task LogIssue_TextsWithSurroundingSpaces_AreSavedTrimmed()
    {
        AddShipAtSeaAndTerminal();
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        await _service.LogIssueAsync(ida, ShipId, new LogIssueRequest(CabinCategoryId, "  Hytt 7312 ", " Låset kärvar.  ", IssueSeverity.Medium), Now);

        var saved = Assert.Single(_issues.Added);
        Assert.Equal("Hytt 7312", saved.Location);
        Assert.Equal("Låset kärvar.", saved.Description);
    }

    // ---- Återkommande problem (KF-6, issue #55) ----

    // Hjälpmetod: Ida loggar "Hytt 7312" i kategorin Hytt på fartyget, vid tiden Now, och det sparade problemet lämnas tillbaka.
    private async Task<Issue> LogCabin7312Async(string location = "Hytt 7312")
    {
        AddShipAtSeaAndTerminal();
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        await _service.LogIssueAsync(ida, ShipId, new LogIssueRequest(CabinCategoryId, location, "Låset går inte att låsa.", IssueSeverity.Medium), Now);

        return Assert.Single(_issues.Added);
    }

    // Första gången en plats loggas är problemet inte återkommande.
    [Fact]
    public async Task LogIssue_NoEarlierIssueAtTheLocation_IsNotRecurring()
    {
        var saved = await LogCabin7312Async();

        Assert.False(saved.IsRecurring);
    }

    // KF-6: samma arbetsplats, kategori och plats inom 30 dagar ger ett återkommande problem.
    [Fact]
    public async Task LogIssue_SameLocationLoggedTenDaysAgo_IsRecurring()
    {
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7312", Now.AddDays(-10));

        var saved = await LogCabin7312Async();

        Assert.True(saved.IsRecurring);
    }

    // Platsen jämförs i standardform: "hytt  7312" med små bokstäver och två mellanslag är samma plats som "Hytt 7312".
    // Det som sparas är ändå platsen så som den skrevs nu.
    [Theory]
    [InlineData("hytt  7312")]
    [InlineData(" HYTT 7312 ")]
    public async Task LogIssue_SameLocationWrittenDifferently_IsRecurring(string written)
    {
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7312", Now.AddDays(-10));

        var saved = await LogCabin7312Async(written);

        Assert.True(saved.IsRecurring);
        Assert.Equal(written.Trim(), saved.Location);
    }

    // Gränsen på 30 dagar: 29 dagar sedan och exakt 30 dagar sedan räknas, 31 dagar sedan gör det inte.
    [Theory]
    [InlineData(29, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    public async Task LogIssue_EarlierIssueNearTheThirtyDayLimit_CountsOnlyWithinTheWindow(int daysAgo, bool expectedRecurring)
    {
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7312", Now.AddDays(-daysAgo));

        var saved = await LogCabin7312Async();

        Assert.Equal(expectedRecurring, saved.IsRecurring);
    }

    // Tidsgränsen som skickas till repositoryt är exakt 30 dagar före tiden då problemet loggas, för rätt arbetsplats och kategori.
    [Fact]
    public async Task LogIssue_AsksForEarlierIssuesThirtyDaysBack()
    {
        await LogCabin7312Async();

        Assert.Equal((ShipId, CabinCategoryId, Now.AddDays(-30)), Assert.Single(_issues.LocationRequests));
    }

    // Samma text på en annan plats i systemet räknas inte: en annan arbetsplats, en annan kategori eller en annan hytt.
    [Fact]
    public async Task LogIssue_EarlierIssuesElsewhere_DoNotMakeItRecurring()
    {
        const int OtherCategoryId = 2;
        _issues.AddEarlier(TerminalId, CabinCategoryId, "Hytt 7312", Now.AddDays(-1));
        _issues.AddEarlier(ShipId, OtherCategoryId, "Hytt 7312", Now.AddDays(-1));
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7313", Now.AddDays(-1));

        var saved = await LogCabin7312Async();

        Assert.False(saved.IsRecurring);
    }

    // Den som nekas får ingen fråga ställd om tidigare problem. Behörigheten avgörs först.
    [Fact]
    public async Task LogIssue_RouteManager_NeverAsksForEarlierIssues()
    {
        AddShipAtSeaAndTerminal();
        var sara = new CurrentUser(SaraId, UserRole.RouteManager, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.LogIssueAsync(sara, ShipId, ValidRequest, Now));

        Assert.Empty(_issues.LocationRequests);
    }

    // ---- Dubblettvarning (US-1.3) ----

    // Idas påhittade inloggning på fartyget, och ett öppet problem som Anton loggade i hytt 7312 för en timme sedan.
    private static readonly CurrentUser IdaOnShip = new(Id: 7, UserRole.Staff, WorkplaceId: ShipId);
    private static readonly OpenIssueItem OpenCabin7312 = new(55, "Hytt 7312", "Hytt", "Anton", Now.AddHours(-1), IsRecurring: false, IssueSeverity.Medium);

    // US-1.3, första kriteriet: samma kategori och plats är redan öppet på fartyget. Ingenting sparas,
    // och felet bär med sig det befintliga problemet, så att appen kan visa det.
    [Fact]
    public async Task LogIssue_SameCategoryAndLocationAlreadyOpen_ThrowsWithTheExistingIssueAndSavesNothing()
    {
        AddShipAtSeaAndTerminal();
        _issues.AddOpenInCategory(ShipId, CabinCategoryId, OpenCabin7312);

        var exception = await Assert.ThrowsAsync<DuplicateIssueException>(
            () => _service.LogIssueAsync(IdaOnShip, ShipId, ValidRequest, Now));

        Assert.Same(OpenCabin7312, exception.ExistingIssue);
        Assert.Equal("Det finns redan ett öppet problem på den här platsen.", exception.Message);
        Assert.Empty(_issues.Added);
    }

    // US-1.3, andra kriteriet: platsen räknas som samma med andra versaler och fler mellanslag.
    [Theory]
    [InlineData("hytt  7312")]
    [InlineData(" HYTT 7312 ")]
    [InlineData("Hytt\t7312")]
    public async Task LogIssue_SameLocationWrittenDifferently_CountsAsDuplicate(string written)
    {
        AddShipAtSeaAndTerminal();
        _issues.AddOpenInCategory(ShipId, CabinCategoryId, OpenCabin7312);
        var request = new LogIssueRequest(CabinCategoryId, written, "Låset går inte att låsa.", IssueSeverity.Medium);

        var exception = await Assert.ThrowsAsync<DuplicateIssueException>(
            () => _service.LogIssueAsync(IdaOnShip, ShipId, request, Now));

        Assert.Equal(55, exception.ExistingIssue.Id);
        Assert.Empty(_issues.Added);
    }

    // "Spara ändå": med ConfirmDuplicate sparas problemet fast samma redan är öppet, och ingen fråga ställs om dubbletter.
    [Fact]
    public async Task LogIssue_DuplicateConfirmed_SavesWithoutAskingForDuplicates()
    {
        AddShipAtSeaAndTerminal();
        _issues.AddOpenInCategory(ShipId, CabinCategoryId, OpenCabin7312);

        await _service.LogIssueAsync(IdaOnShip, ShipId, ValidRequest with { ConfirmDuplicate = true }, Now);

        Assert.Equal("Hytt 7312", Assert.Single(_issues.Added).Location);
        Assert.Empty(_issues.OpenInCategoryRequests);
    }

    // De två reglerna hänger ihop: ett problem som sparas med "Spara ändå" har samma plats loggad inom 30 dagar
    // och märks därför som återkommande (KF-6).
    [Fact]
    public async Task LogIssue_DuplicateConfirmed_IsMarkedAsRecurring()
    {
        AddShipAtSeaAndTerminal();
        _issues.AddOpenInCategory(ShipId, CabinCategoryId, OpenCabin7312);
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7312", Now.AddHours(-1));

        await _service.LogIssueAsync(IdaOnShip, ShipId, ValidRequest with { ConfirmDuplicate = true }, Now);

        Assert.True(Assert.Single(_issues.Added).IsRecurring);
    }

    // Öppna problem som inte är samma problem ger ingen varning: en annan hytt, en annan kategori eller en annan arbetsplats.
    [Fact]
    public async Task LogIssue_OpenIssuesElsewhere_SavesWithoutWarning()
    {
        const int OtherCategoryId = 2;
        AddShipAtSeaAndTerminal();
        _issues.AddOpenInCategory(ShipId, CabinCategoryId, OpenCabin7312 with { Id = 56, Location = "Hytt 7313" });
        _issues.AddOpenInCategory(ShipId, OtherCategoryId, OpenCabin7312 with { Id = 57 });
        _issues.AddOpenInCategory(TerminalId, CabinCategoryId, OpenCabin7312 with { Id = 58 });

        await _service.LogIssueAsync(IdaOnShip, ShipId, ValidRequest, Now);

        Assert.Single(_issues.Added);
    }

    // Frågan om dubbletter ställs för arbetsplatsen i adressen och kategorin i anropet.
    [Fact]
    public async Task LogIssue_AsksForOpenIssuesOnTheWorkplaceInTheCategory()
    {
        AddShipAtSeaAndTerminal();

        await _service.LogIssueAsync(IdaOnShip, ShipId, ValidRequest, Now);

        Assert.Equal((ShipId, CabinCategoryId), Assert.Single(_issues.OpenInCategoryRequests));
    }

    // Finns flera öppna på samma plats (någon har valt "Spara ändå" förut) visas det första som repositoryt lämnar, alltså det äldsta.
    [Fact]
    public async Task LogIssue_SeveralOpenAtTheLocation_ReportsTheFirstOne()
    {
        AddShipAtSeaAndTerminal();
        _issues.AddOpenInCategory(ShipId, CabinCategoryId, OpenCabin7312);
        _issues.AddOpenInCategory(ShipId, CabinCategoryId, OpenCabin7312 with { Id = 60, CreatedAt = Now.AddMinutes(-5) });

        var exception = await Assert.ThrowsAsync<DuplicateIssueException>(
            () => _service.LogIssueAsync(IdaOnShip, ShipId, ValidRequest, Now));

        Assert.Equal(55, exception.ExistingIssue.Id);
    }

    // MB-3: den som inte får logga på arbetsplatsen nekas innan någon fråga ställs. Varningen kan därför
    // inte användas för att ta reda på vilka problem som är öppna på en annan arbetsplats.
    [Theory]
    [InlineData(UserRole.Staff, TerminalId)]
    [InlineData(UserRole.ShiftLeader, TerminalId)]
    [InlineData(UserRole.RouteManager, null)]
    [InlineData(UserRole.Admin, null)]
    public async Task LogIssue_UserWhoMayNotLogHere_GetsForbiddenAndNoDuplicateQuestionIsAsked(UserRole role, int? workplaceId)
    {
        AddShipAtSeaAndTerminal();
        _issues.AddOpenInCategory(ShipId, CabinCategoryId, OpenCabin7312);
        var user = new CurrentUser(SaraId, role, workplaceId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.LogIssueAsync(user, ShipId, ValidRequest, Now));

        Assert.Empty(_issues.OpenInCategoryRequests);
    }

    // ---- Söka i arkivet (US-3.3, KF-4) ----

    // En träff som låtsasrepositoryt lämnar tillbaka: hytt 7312, åtgärdad av Anton för tolv dagar sedan.
    private static readonly ClosedIssueItem ClosedCabin7312 =
        new(70, "Hytt 7312", "Hytt", IssueStatus.Resolved, Now.AddDays(-12), "Anton", "Bytte låscylinder.");

    // US-3.3, första kriteriet, och behörighetsmatrisen: personal och skiftledare söker på sin egen arbetsplats
    // och får träffarna med status och vad som gjordes.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task SearchClosed_OwnWorkplace_ReturnsTheHitsWithStatusAndClosingComment(UserRole role)
    {
        _issues.SearchResult.Add(ClosedCabin7312);
        var user = new CurrentUser(Id: 7, role, WorkplaceId: ShipId);

        var hits = await _service.SearchClosedIssuesAsync(user, ShipId, "hytt 7312", closedFromUtc: null);

        var hit = Assert.Single(hits);
        Assert.Equal(IssueStatus.Resolved, hit.Status);
        Assert.Equal("Bytte låscylinder.", hit.ClosingComment);
    }

    // Behörighetsmatrisen: ruttansvarig söker i arkivet för arbetsplatser på sin egen rutt.
    [Fact]
    public async Task SearchClosed_RouteManagerOnOwnRoute_IsAllowed()
    {
        _workplaces.AddManagedWorkplace(ShipId, SaraId);
        var sara = new CurrentUser(SaraId, UserRole.RouteManager, WorkplaceId: null);

        await _service.SearchClosedIssuesAsync(sara, ShipId, "", closedFromUtc: null);

        Assert.Single(_issues.SearchRequests);
    }

    // #87: admin får söka i arkivet på vilken arbetsplats som helst. Sökningen görs mot just den arbetsplatsen.
    // (Fram till beslut 92 stod admin bland dem som nekas i testet under.)
    [Fact]
    public async Task SearchClosed_Admin_IsAllowedOnAnyWorkplace()
    {
        _issues.SearchResult.Add(ClosedCabin7312);
        var admin = new CurrentUser(Id: 99, UserRole.Admin, WorkplaceId: null);

        var hits = await _service.SearchClosedIssuesAsync(admin, ShipId, "hytt 7312", closedFromUtc: null);

        Assert.Single(hits);
        Assert.Single(_issues.SearchRequests);
    }

    // #87: en arbetsplats som inte finns ger admin samma nej som alla andra, och ingen sökning görs.
    [Fact]
    public async Task SearchClosed_AdminAndWorkplaceThatDoesNotExist_ThrowsForbiddenWithoutSearching()
    {
        var admin = new CurrentUser(Id: 99, UserRole.Admin, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.SearchClosedIssuesAsync(admin, 404, "hytt", closedFromUtc: null));

        Assert.Empty(_issues.SearchRequests);
    }

    // US-5.2 och MB-3: den som inte får se arbetsplatsen nekas, och ingen sökning görs. Det gäller personal och
    // skiftledare från terminalen, och en ruttansvarig utan koppling till rutten.
    [Theory]
    [InlineData(UserRole.Staff, TerminalId)]
    [InlineData(UserRole.ShiftLeader, TerminalId)]
    [InlineData(UserRole.RouteManager, null)]
    public async Task SearchClosed_UserWhoMayNotSeeTheWorkplace_ThrowsForbiddenWithoutSearching(UserRole role, int? workplaceId)
    {
        _issues.SearchResult.Add(ClosedCabin7312);
        var user = new CurrentUser(Id: 7, role, workplaceId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.SearchClosedIssuesAsync(user, ShipId, "hytt 7312", closedFromUtc: null));

        Assert.Empty(_issues.SearchRequests);
    }

    // Söktexten delas i ord. Extra mellanslag och tabbar ger inga tomma ord, så "hytt  7312" blir samma två ord som "hytt 7312".
    [Theory]
    [InlineData("hytt 7312")]
    [InlineData("  hytt   7312  ")]
    [InlineData("hytt\t7312")]
    public async Task SearchClosed_QueryIsSplitIntoWordsWithoutEmptyOnes(string query)
    {
        await _service.SearchClosedIssuesAsync(IdaOnShip, ShipId, query, closedFromUtc: null);

        Assert.Equal(new[] { "hytt", "7312" }, Assert.Single(_issues.SearchRequests).Words);
    }

    // Ett tomt sökfält är tillåtet och ger en sökning utan ord, alltså allt som stängdes under perioden.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task SearchClosed_EmptyQuery_SearchesWithoutWords(string? query)
    {
        await _service.SearchClosedIssuesAsync(IdaOnShip, ShipId, query, closedFromUtc: null);

        Assert.Empty(Assert.Single(_issues.SearchRequests).Words);
    }

    // Sökningen görs på arbetsplatsen i anropet, med periodens början oförändrad och med taket på 50 träffar.
    [Fact]
    public async Task SearchClosed_PassesWorkplacePeriodAndLimitToTheRepository()
    {
        var from = Now.AddYears(-1);

        await _service.SearchClosedIssuesAsync(IdaOnShip, ShipId, "hytt", from);

        var request = Assert.Single(_issues.SearchRequests);
        Assert.Equal(ShipId, request.WorkplaceId);
        Assert.Equal(from, request.ClosedFromUtc);
        Assert.Equal(50, request.Limit);
    }

    // Perioden "Allt": utan början skickas null vidare, och då gäller ingen gräns.
    [Fact]
    public async Task SearchClosed_NoPeriod_PassesNullToTheRepository()
    {
        await _service.SearchClosedIssuesAsync(IdaOnShip, ShipId, "hytt", closedFromUtc: null);

        Assert.Null(Assert.Single(_issues.SearchRequests).ClosedFromUtc);
    }

    // En söktext på 100 tecken går bra, 101 nekas med ett svenskt meddelande, och då görs ingen sökning.
    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public async Task SearchClosed_QueryLength_IsLimitedToOneHundredCharacters(int length, bool expectedAllowed)
    {
        var query = new string('a', length);

        if (expectedAllowed)
        {
            await _service.SearchClosedIssuesAsync(IdaOnShip, ShipId, query, closedFromUtc: null);
            Assert.Single(_issues.SearchRequests);
        }
        else
        {
            var exception = await Assert.ThrowsAsync<DomainException>(() => _service.SearchClosedIssuesAsync(IdaOnShip, ShipId, query, closedFromUtc: null));
            Assert.Equal("Sökningen får vara högst 100 tecken.", exception.Message);
            Assert.Empty(_issues.SearchRequests);
        }
    }

    // Behörigheten avgörs före allt annat: den som inte får se arbetsplatsen får 403 även med en för lång söktext.
    [Fact]
    public async Task SearchClosed_ForbiddenUserWithTooLongQuery_GetsForbiddenNotDomainException()
    {
        // En ruttansvarig utan koppling till fartygets rutt. (Förut var det admin, som sedan #87 får söka.)
        var stranger = new CurrentUser(Id: 99, UserRole.RouteManager, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.SearchClosedIssuesAsync(stranger, ShipId, new string('a', 500), closedFromUtc: null));
    }

    // ---- Kommentera ett problem (US-1.5, MB-3) ----

    private const int OpenShipIssueId = 300;
    private static readonly AddCommentRequest ValidComment = new("Tekniker kallad.");

    // Hjälpmetod: lägger in ett öppet problem på fartyget, loggat en timme före Now, och lämnar tillbaka det.
    private Issue AddOpenIssueOnShip()
    {
        var issue = new Issue(ShipId, departureId: null, CabinCategoryId, createdById: 7, "Hytt 7312", "Låset går inte att låsa.", severity: IssueSeverity.Medium, Now.AddHours(-1));
        _issues.AddExisting(OpenShipIssueId, issue);
        return issue;
    }

    // US-1.5, första kriteriet: kommentaren hamnar i historiken med vem som skrev den och när, och sparas.
    // Både personal och skiftledare på arbetsplatsen får kommentera.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task AddComment_OnOwnWorkplace_AddsCommentWithUserAndTimeAndSaves(UserRole role)
    {
        var issue = AddOpenIssueOnShip();
        var user = new CurrentUser(Id: 8, role, WorkplaceId: ShipId);

        await _service.AddCommentAsync(user, OpenShipIssueId, new AddCommentRequest("  Tekniker kallad.  "), Now);

        // Historiken har nu två händelser: "Skapad" och kommentaren.
        Assert.Equal(2, issue.Events.Count);
        var comment = issue.Events.Last();
        Assert.Equal(IssueEventType.Comment, comment.Type);
        Assert.Equal("Tekniker kallad.", comment.Comment);
        Assert.Equal(8, comment.UserId);
        Assert.Equal(Now, comment.At);

        // En kommentar ändrar inte statusen.
        Assert.Equal(IssueStatus.Open, issue.Status);
        Assert.Equal(1, _issues.SaveCount);
    }

    // US-1.5, andra kriteriet: en tom kommentar sparas inte. Det gäller även en som bara är mellanslag, och en som saknas helt.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task AddComment_EmptyComment_ThrowsDomainExceptionAndSavesNothing(string? text)
    {
        var issue = AddOpenIssueOnShip();
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        var exception = await Assert.ThrowsAsync<DomainException>(
            () => _service.AddCommentAsync(ida, OpenShipIssueId, new AddCommentRequest(text), Now));

        Assert.Equal("Kommentar måste anges.", exception.Message);
        Assert.Single(issue.Events);
        Assert.Equal(0, _issues.SaveCount);
    }

    // MB-3: den som arbetar på en annan arbetsplats får inte kommentera, och inget sparas.
    [Fact]
    public async Task AddComment_StaffOnAnotherWorkplace_ThrowsForbiddenAndSavesNothing()
    {
        var issue = AddOpenIssueOnShip();
        var omar = new CurrentUser(Id: 9, UserRole.Staff, WorkplaceId: TerminalId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.AddCommentAsync(omar, OpenShipIssueId, ValidComment, Now));

        Assert.Single(issue.Events);
        Assert.Equal(0, _issues.SaveCount);
    }

    // Behörighetsmatrisen: ruttansvarig får läsa problemen på sin rutt men inte kommentera, och admin inte heller.
    [Theory]
    [InlineData(UserRole.RouteManager)]
    [InlineData(UserRole.Admin)]
    public async Task AddComment_RoleWithoutWorkplace_ThrowsForbiddenAndSavesNothing(UserRole role)
    {
        var issue = AddOpenIssueOnShip();
        _workplaces.AddManagedWorkplace(ShipId, SaraId);
        var user = new CurrentUser(SaraId, role, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.AddCommentAsync(user, OpenShipIssueId, ValidComment, Now));

        Assert.Single(issue.Events);
        Assert.Equal(0, _issues.SaveCount);
    }

    // Ett problem som inte finns ger samma nej, med samma text, som ett problem på en annan arbetsplats.
    // Svaret avslöjar alltså inte vilka id som finns.
    [Fact]
    public async Task AddComment_IssueDoesNotExist_ThrowsSameForbiddenAsForAnotherWorkplace()
    {
        AddOpenIssueOnShip();
        var omar = new CurrentUser(Id: 9, UserRole.Staff, WorkplaceId: TerminalId);

        var missing = await Assert.ThrowsAsync<ForbiddenException>(() => _service.AddCommentAsync(omar, 999, ValidComment, Now));
        var notMine = await Assert.ThrowsAsync<ForbiddenException>(() => _service.AddCommentAsync(omar, OpenShipIssueId, ValidComment, Now));

        Assert.Equal(notMine.Message, missing.Message);
    }

    // Behörigheten avgörs före texten: den som inte får kommentera får 403 även med en tom kommentar (beslut 38).
    [Fact]
    public async Task AddComment_EmptyCommentOnAnotherWorkplace_ThrowsForbiddenNotDomainException()
    {
        AddOpenIssueOnShip();
        var omar = new CurrentUser(Id: 9, UserRole.Staff, WorkplaceId: TerminalId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.AddCommentAsync(omar, OpenShipIssueId, new AddCommentRequest(""), Now));
    }

    // Ett stängt problem är arkiverat och kan inte kommenteras. Historiken är som den var när det stängdes (MB-2).
    [Fact]
    public async Task AddComment_ClosedIssue_ThrowsDomainExceptionAndSavesNothing()
    {
        var issue = AddOpenIssueOnShip();
        issue.Close(userId: 8, IssueStatus.Resolved, "Bytte låscylinder.", Now.AddMinutes(-10));
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.AddCommentAsync(ida, OpenShipIssueId, ValidComment, Now));

        Assert.Equal("Problemet är stängt och kan inte kommenteras.", exception.Message);
        Assert.Equal(2, issue.Events.Count);
        Assert.Equal(0, _issues.SaveCount);
    }

    // ---- Stänga ett problem (US-1.6, MB-1) ----

    // Anton är skiftledare på fartyget. Ett nytt problem har version 1, så det är den han har sett.
    private static readonly CurrentUser Anton = new(Id: 8, UserRole.ShiftLeader, WorkplaceId: ShipId);
    private static readonly CloseIssueRequest ValidClose = new(IssueStatus.Resolved, "Bytte låscylinder.", Version: 1);

    // US-1.6, första och andra kriteriet: skiftledaren stänger med en kommentar, som Åtgärdad eller
    // Kan inte åtgärdas ombord. Problemet får den statusen, kommentaren hamnar i historiken och allt sparas.
    [Theory]
    [InlineData(IssueStatus.Resolved)]
    [InlineData(IssueStatus.CannotBeResolvedOnBoard)]
    public async Task CloseIssue_ShiftLeaderOnOwnWorkplace_ClosesWithStatusCommentUserAndTime(IssueStatus status)
    {
        var issue = AddOpenIssueOnShip();

        await _service.CloseIssueAsync(Anton, OpenShipIssueId, new CloseIssueRequest(status, "  Bytte låscylinder.  ", Version: 1), Now);

        Assert.Equal(status, issue.Status);
        Assert.Equal(Anton.Id, issue.ClosedById);
        Assert.Equal(Now, issue.ClosedAt);

        var closing = issue.Events.Last();
        Assert.Equal(IssueEventType.Closed, closing.Type);
        Assert.Equal(status, closing.ToStatus);
        Assert.Equal("Bytte låscylinder.", closing.Comment);
        Assert.Equal(Anton.Id, closing.UserId);
        Assert.Equal(1, _issues.SaveCount);
    }

    // MB-1: personal får inte stänga, inte ens på sin egen arbetsplats. Problemet är fortfarande öppet.
    [Fact]
    public async Task CloseIssue_StaffOnOwnWorkplace_ThrowsForbiddenAndIssueStaysOpen()
    {
        var issue = AddOpenIssueOnShip();
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CloseIssueAsync(ida, OpenShipIssueId, ValidClose, Now));

        Assert.Equal(IssueStatus.Open, issue.Status);
        Assert.Single(issue.Events);
        Assert.Equal(0, _issues.SaveCount);
    }

    // Behörighetsmatrisen: en skiftledare på en annan arbetsplats får inte stänga, och inte ruttansvarig eller admin.
    [Theory]
    [InlineData(UserRole.ShiftLeader, TerminalId)]
    [InlineData(UserRole.RouteManager, null)]
    [InlineData(UserRole.Admin, null)]
    public async Task CloseIssue_AnyoneButTheShiftLeaderOfTheWorkplace_ThrowsForbiddenAndIssueStaysOpen(UserRole role, int? workplaceId)
    {
        var issue = AddOpenIssueOnShip();
        _workplaces.AddManagedWorkplace(ShipId, SaraId);
        var user = new CurrentUser(SaraId, role, workplaceId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CloseIssueAsync(user, OpenShipIssueId, ValidClose, Now));

        Assert.Equal(IssueStatus.Open, issue.Status);
        Assert.Equal(0, _issues.SaveCount);
    }

    // Ett problem som inte finns ger samma nej, med samma text, som ett problem användaren inte får stänga.
    [Fact]
    public async Task CloseIssue_IssueDoesNotExist_ThrowsSameForbiddenAsForStaff()
    {
        AddOpenIssueOnShip();
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        var missing = await Assert.ThrowsAsync<ForbiddenException>(() => _service.CloseIssueAsync(ida, 999, ValidClose, Now));
        var notAllowed = await Assert.ThrowsAsync<ForbiddenException>(() => _service.CloseIssueAsync(ida, OpenShipIssueId, ValidClose, Now));

        Assert.Equal(notAllowed.Message, missing.Message);
    }

    // US-1.6, tredje kriteriet: utan kommentar nekas stängningen, med en text som ber om vad som gjordes.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task CloseIssue_EmptyComment_ThrowsDomainExceptionAndIssueStaysOpen(string? comment)
    {
        var issue = AddOpenIssueOnShip();

        var exception = await Assert.ThrowsAsync<DomainException>(
            () => _service.CloseIssueAsync(Anton, OpenShipIssueId, ValidClose with { Comment = comment }, Now));

        Assert.Equal("Skriv vad som gjordes innan problemet stängs.", exception.Message);
        Assert.Equal(IssueStatus.Open, issue.Status);
        Assert.Equal(0, _issues.SaveCount);
    }

    // Ett problem kan bara stängas som Åtgärdad eller Kan inte åtgärdas ombord. "Öppen" och en saknad status nekas.
    [Theory]
    [InlineData(IssueStatus.Open)]
    [InlineData(null)]
    public async Task CloseIssue_StatusIsOpenOrMissing_ThrowsDomainExceptionAndIssueStaysOpen(IssueStatus? status)
    {
        var issue = AddOpenIssueOnShip();

        await Assert.ThrowsAsync<DomainException>(
            () => _service.CloseIssueAsync(Anton, OpenShipIssueId, ValidClose with { Status = status }, Now));

        Assert.Equal(IssueStatus.Open, issue.Status);
        Assert.Equal(0, _issues.SaveCount);
    }

    // US-1.6, fjärde kriteriet: Anton tittar på version 1. Under tiden kommenterar Ida, och problemet får version 2.
    // När Anton stänger nekas det med ConflictException, och problemet är fortfarande öppet med Idas kommentar kvar.
    [Fact]
    public async Task CloseIssue_SomeoneElseCommentedMeanwhile_ThrowsConflictAndIssueStaysOpen()
    {
        var issue = AddOpenIssueOnShip();
        issue.AddComment(userId: 7, "Tekniker är redan här.", Now.AddMinutes(-5));

        await Assert.ThrowsAsync<ConflictException>(() => _service.CloseIssueAsync(Anton, OpenShipIssueId, ValidClose, Now));

        Assert.Equal(IssueStatus.Open, issue.Status);
        Assert.Equal(2, issue.Events.Count);
        Assert.Equal(0, _issues.SaveCount);
    }

    // Efter att ha läst det senaste läget (version 2) kan Anton försöka igen, och då går det.
    [Fact]
    public async Task CloseIssue_RetryWithTheLatestVersion_Closes()
    {
        var issue = AddOpenIssueOnShip();
        issue.AddComment(userId: 7, "Tekniker är redan här.", Now.AddMinutes(-5));

        await _service.CloseIssueAsync(Anton, OpenShipIssueId, ValidClose with { Version = issue.Version }, Now);

        Assert.Equal(IssueStatus.Resolved, issue.Status);
        Assert.Equal(1, _issues.SaveCount);
    }

    // Ett anrop utan version nekas. Utan den går det inte att veta vilket läge användaren tittade på.
    [Fact]
    public async Task CloseIssue_VersionIsMissing_ThrowsDomainExceptionAndIssueStaysOpen()
    {
        var issue = AddOpenIssueOnShip();

        await Assert.ThrowsAsync<DomainException>(
            () => _service.CloseIssueAsync(Anton, OpenShipIssueId, ValidClose with { Version = null }, Now));

        Assert.Equal(IssueStatus.Open, issue.Status);
    }

    // Behörigheten avgörs före allt annat: personal får 403 även med fel version och tom kommentar (MB-1, beslut 38).
    [Fact]
    public async Task CloseIssue_StaffWithInvalidRequest_ThrowsForbiddenNotConflictOrDomainException()
    {
        AddOpenIssueOnShip();
        var ida = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        await Assert.ThrowsAsync<ForbiddenException>(
            () => _service.CloseIssueAsync(ida, OpenShipIssueId, new CloseIssueRequest(null, "", Version: 99), Now));
    }

    // Två skiftledare stänger samma problem. Den som kommer sist tittar på en gammal version och får ConflictException.
    // Den första stängningen står kvar orörd.
    [Fact]
    public async Task CloseIssue_AlreadyClosedBySomeoneElse_ThrowsConflictAndKeepsFirstClosing()
    {
        var issue = AddOpenIssueOnShip();
        await _service.CloseIssueAsync(Anton, OpenShipIssueId, ValidClose, Now);

        var second = new CloseIssueRequest(IssueStatus.CannotBeResolvedOnBoard, "Går inte att laga.", Version: 1);
        await Assert.ThrowsAsync<ConflictException>(() => _service.CloseIssueAsync(Anton, OpenShipIssueId, second, Now.AddMinutes(1)));

        Assert.Equal(IssueStatus.Resolved, issue.Status);
        Assert.Equal(Now, issue.ClosedAt);
        Assert.Equal(1, _issues.SaveCount);
    }

    // ---- Rätta ett problem (US-1.8, MB-7) ----

    // En andra kategori, så att en rättning kan byta kategori.
    private const int ShopCategoryId = 2;

    // Idas kollega på fartyget, också personal.
    private static readonly CurrentUser KollegaOnShip = new(Id: 9, UserRole.Staff, WorkplaceId: ShipId);

    // En rättning som ändrar alla fyra fälten. Version 1 är versionen ett nyloggat problem har.
    private static readonly CorrectIssueRequest ValidCorrection =
        new(ShopCategoryId, "Hytt 7321", "Låset går inte att låsa inifrån.", IssueSeverity.High, Version: 1);

    // Hjälpmetod: lägger in skiftet som pågår på fartyget, från fyra timmar före Now till åtta timmar efter.
    // Problemet från AddOpenIssueOnShip loggades en timme före Now, alltså under det här skiftet.
    private void AddOngoingShiftOnShip()
    {
        _shifts.Add(new Shift(ShipId, shiftLeaderId: Anton.Id, Now.AddHours(-4), Now.AddHours(8)));
    }

    // Hjälpmetod: kontrollerar att problemet från AddOpenIssueOnShip är orört och att inget sparades.
    private void AssertUntouched(Issue issue)
    {
        Assert.Equal(CabinCategoryId, issue.CategoryId);
        Assert.Equal("Hytt 7312", issue.Location);
        Assert.Equal("Låset går inte att låsa.", issue.Description);
        Assert.Equal(IssueSeverity.Medium, issue.Severity);
        Assert.DoesNotContain(issue.Events, issueEvent => issueEvent.Type == IssueEventType.Corrected);
        Assert.Equal(0, _issues.SaveCount);
    }

    // US-1.8, första kriteriet: Ida rättar sitt eget problem under skiftet det loggades i.
    // De nya uppgifterna gäller, historiken säger vem, när och vad som stod förut, och ändringen sparas.
    [Fact]
    public async Task CorrectIssue_StaffOwnIssueSameShift_CorrectsAndSavesWithHistory()
    {
        var issue = AddOpenIssueOnShip();
        AddOngoingShiftOnShip();

        await _service.CorrectIssueAsync(IdaOnShip, OpenShipIssueId, ValidCorrection, Now);

        Assert.Equal(ShopCategoryId, issue.CategoryId);
        Assert.Equal("Hytt 7321", issue.Location);
        Assert.Equal("Låset går inte att låsa inifrån.", issue.Description);
        Assert.Equal(IssueSeverity.High, issue.Severity);

        var correction = issue.Events.Last();
        Assert.Equal(IssueEventType.Corrected, correction.Type);
        Assert.Equal(IdaOnShip.Id, correction.UserId);
        Assert.Equal(Now, correction.At);
        Assert.Equal(CabinCategoryId, correction.PreviousCategoryId);
        Assert.Equal("Hytt 7312", correction.PreviousLocation);
        Assert.Equal("Låset går inte att låsa.", correction.PreviousDescription);
        Assert.Equal(IssueSeverity.Medium, correction.PreviousSeverity);
        Assert.Equal(1, _issues.SaveCount);

        // Frågan om skiftet gällde problemets arbetsplats och tiden då det loggades.
        Assert.Equal((ShipId, Now.AddHours(-1)), Assert.Single(_shifts.Requests));
    }

    // MB-7, första punkten: en kollega på samma arbetsplats, under samma skift, får inte rätta Idas problem.
    [Fact]
    public async Task CorrectIssue_StaffColleaguesIssue_ThrowsForbiddenAndChangesNothing()
    {
        var issue = AddOpenIssueOnShip();
        AddOngoingShiftOnShip();

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CorrectIssueAsync(KollegaOnShip, OpenShipIssueId, ValidCorrection, Now));

        AssertUntouched(issue);
    }

    // MB-7, andra punkten: Ida får inte rätta sitt eget problem när skiftet det loggades under är slut.
    // Ett nytt skift pågår, men det är inte samma skift.
    [Fact]
    public async Task CorrectIssue_StaffOwnIssueAfterShiftEnded_ThrowsForbiddenAndChangesNothing()
    {
        var issue = AddOpenIssueOnShip();
        AddOngoingShiftOnShip();
        _shifts.Add(new Shift(ShipId, shiftLeaderId: 11, Now.AddHours(8), Now.AddHours(20)));
        var duringNextShift = Now.AddHours(9);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CorrectIssueAsync(IdaOnShip, OpenShipIssueId, ValidCorrection, duringNextShift));

        AssertUntouched(issue);
    }

    // Gränsen: i samma ögonblick som skiftet slutar pågår det inte längre (samma regel som Shift.IsOngoingAt).
    [Fact]
    public async Task CorrectIssue_StaffOwnIssueExactlyWhenShiftEnds_ThrowsForbidden()
    {
        var issue = AddOpenIssueOnShip();
        AddOngoingShiftOnShip();

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CorrectIssueAsync(IdaOnShip, OpenShipIssueId, ValidCorrection, Now.AddHours(8)));

        AssertUntouched(issue);
    }

    // Och en minut innan skiftet slutar går det fortfarande.
    [Fact]
    public async Task CorrectIssue_StaffOwnIssueOneMinuteBeforeShiftEnds_Corrects()
    {
        var issue = AddOpenIssueOnShip();
        AddOngoingShiftOnShip();

        await _service.CorrectIssueAsync(IdaOnShip, OpenShipIssueId, ValidCorrection, Now.AddHours(8).AddMinutes(-1));

        Assert.Equal("Hytt 7321", issue.Location);
        Assert.Equal(1, _issues.SaveCount);
    }

    // UC-9: ett problem som loggades när inget skift pågick kan bara rättas av skiftledaren.
    [Fact]
    public async Task CorrectIssue_StaffOwnIssueLoggedOutsideAnyShift_ThrowsForbidden()
    {
        var issue = AddOpenIssueOnShip();
        // Skiftet börjar först efter att problemet loggades (en timme före Now).
        _shifts.Add(new Shift(ShipId, shiftLeaderId: Anton.Id, Now.AddMinutes(-30), Now.AddHours(8)));

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CorrectIssueAsync(IdaOnShip, OpenShipIssueId, ValidCorrection, Now));

        AssertUntouched(issue);
    }

    // Ett skift på en annan arbetsplats räknas inte. Här pågår bara terminalens skift.
    [Fact]
    public async Task CorrectIssue_StaffOwnIssueOnlyOtherWorkplaceHasShift_ThrowsForbidden()
    {
        var issue = AddOpenIssueOnShip();
        _shifts.Add(new Shift(TerminalId, shiftLeaderId: 21, Now.AddHours(-4), Now.AddHours(8)));

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CorrectIssueAsync(IdaOnShip, OpenShipIssueId, ValidCorrection, Now));

        AssertUntouched(issue);
    }

    // US-1.8, andra kriteriet: skiftledaren rättar ett problem som någon annan loggade, och inget skift behöver pågå.
    // Frågan om skiftet ställs aldrig för skiftledaren.
    [Fact]
    public async Task CorrectIssue_ShiftLeaderOthersIssueNoShift_CorrectsWithoutAskingAboutShifts()
    {
        var issue = AddOpenIssueOnShip();

        await _service.CorrectIssueAsync(Anton, OpenShipIssueId, ValidCorrection, Now.AddDays(3));

        Assert.Equal("Hytt 7321", issue.Location);
        Assert.Equal(Anton.Id, issue.Events.Last().UserId);
        Assert.Equal(1, _issues.SaveCount);
        Assert.Empty(_shifts.Requests);
    }

    // MB-7, fjärde punkten: annan arbetsplats, ruttansvarig och admin nekas, också med ett i övrigt korrekt anrop.
    [Theory]
    [InlineData(UserRole.Staff, TerminalId)]
    [InlineData(UserRole.ShiftLeader, TerminalId)]
    [InlineData(UserRole.RouteManager, null)]
    [InlineData(UserRole.Admin, null)]
    public async Task CorrectIssue_OtherWorkplaceOrRole_ThrowsForbiddenAndChangesNothing(UserRole role, int? workplaceId)
    {
        var issue = AddOpenIssueOnShip();
        AddOngoingShiftOnShip();
        // Användaren har samma id som den som loggade problemet, så det är rollen och arbetsplatsen som avgör.
        var user = new CurrentUser(Id: 7, role, workplaceId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CorrectIssueAsync(user, OpenShipIssueId, ValidCorrection, Now));

        AssertUntouched(issue);
        Assert.Empty(_shifts.Requests);
    }

    // Ett problem som inte finns ger samma nej som ett problem man inte får rätta (MB-3).
    [Fact]
    public async Task CorrectIssue_IssueThatDoesNotExist_ThrowsForbidden()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CorrectIssueAsync(Anton, issueId: 999, ValidCorrection, Now));

        Assert.Equal(0, _issues.SaveCount);
    }

    // Den som nekas får 403 också när anropet är tomt. Behörigheten prövas före innehållet.
    [Fact]
    public async Task CorrectIssue_ColleagueWithEmptyRequest_ThrowsForbiddenNotValidation()
    {
        AddOpenIssueOnShip();
        AddOngoingShiftOnShip();
        var empty = new CorrectIssueRequest(null, null, null, null, null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CorrectIssueAsync(KollegaOnShip, OpenShipIssueId, empty, Now));
    }

    // MB-7, tredje punkten: ett stängt problem kan inte rättas, inte heller av skiftledaren.
    // Anropet har rätt version (2 efter stängningen), så det är regeln om stängda problem som säger nej.
    [Fact]
    public async Task CorrectIssue_ClosedIssueByShiftLeader_ThrowsDomainExceptionAndChangesNothing()
    {
        var issue = AddOpenIssueOnShip();
        issue.Close(Anton.Id, IssueStatus.Resolved, "Bytte låscylinder.", Now.AddMinutes(-10));

        await Assert.ThrowsAsync<DomainException>(() => _service.CorrectIssueAsync(Anton, OpenShipIssueId, ValidCorrection with { Version = 2 }, Now));

        AssertUntouched(issue);
        Assert.Equal(IssueStatus.Resolved, issue.Status);
    }

    // US-1.8, fjärde kriteriet: töms alla fyra fälten får användaren veta vilka som saknas, och inget sparas.
    [Fact]
    public async Task CorrectIssue_AllFieldsEmptied_ThrowsValidationForAllFourFields()
    {
        var issue = AddOpenIssueOnShip();
        AddOngoingShiftOnShip();
        var emptied = new CorrectIssueRequest(null, "  ", "", null, Version: 1);

        var exception = await Assert.ThrowsAsync<ValidationException>(() => _service.CorrectIssueAsync(IdaOnShip, OpenShipIssueId, emptied, Now));

        var fields = exception.Errors.Select(error => error.PropertyName).OrderBy(name => name).ToList();
        Assert.Equal(new[] { "CategoryId", "Description", "Location", "Severity" }, fields);
        AssertUntouched(issue);
    }

    // En kategori som inte finns i listan nekas, och inget sparas.
    [Fact]
    public async Task CorrectIssue_CategoryThatDoesNotExist_ThrowsDomainExceptionAndChangesNothing()
    {
        var issue = AddOpenIssueOnShip();
        AddOngoingShiftOnShip();

        await Assert.ThrowsAsync<DomainException>(() => _service.CorrectIssueAsync(IdaOnShip, OpenShipIssueId, ValidCorrection with { CategoryId = 999 }, Now));

        AssertUntouched(issue);
    }

    // UC-9, flöde 4c: någon annan har ändrat problemet under tiden. Versionen stämmer inte, och rättningen nekas med 409.
    [Fact]
    public async Task CorrectIssue_StaleVersion_ThrowsConflictAndChangesNothing()
    {
        var issue = AddOpenIssueOnShip();
        AddOngoingShiftOnShip();
        // Anton kommenterar. Problemet får version 2, men Idas anrop har fortfarande version 1.
        issue.AddComment(Anton.Id, "Tekniker kallad.", Now.AddMinutes(-5));

        await Assert.ThrowsAsync<ConflictException>(() => _service.CorrectIssueAsync(IdaOnShip, OpenShipIssueId, ValidCorrection, Now));

        AssertUntouched(issue);
    }

    // Saknas versionen går det inte att veta vilken bild användaren hade, och då sparas inget.
    [Fact]
    public async Task CorrectIssue_MissingVersion_ThrowsDomainExceptionAndChangesNothing()
    {
        var issue = AddOpenIssueOnShip();
        AddOngoingShiftOnShip();

        await Assert.ThrowsAsync<DomainException>(() => _service.CorrectIssueAsync(IdaOnShip, OpenShipIssueId, ValidCorrection with { Version = null }, Now));

        AssertUntouched(issue);
    }

    // UC-9, flöde 4a: sparar användaren utan att ha ändrat något sparas inget och historiken får ingen rad.
    [Fact]
    public async Task CorrectIssue_NothingChanged_SavesNothingAndAddsNoEvent()
    {
        var issue = AddOpenIssueOnShip();
        AddOngoingShiftOnShip();
        var same = new CorrectIssueRequest(CabinCategoryId, "Hytt 7312", "Låset går inte att låsa.", IssueSeverity.Medium, Version: 1);

        await _service.CorrectIssueAsync(IdaOnShip, OpenShipIssueId, same, Now);

        AssertUntouched(issue);
        Assert.Equal(1, issue.Version);
    }

    // ---- Rättning och återkommande (US-1.8, tredje kriteriet) ----

    // En rättning som bara byter plats, från hytt 7312 till hytt 7321.
    private static readonly CorrectIssueRequest MoveToCabin7321 =
        new(CabinCategoryId, "Hytt 7321", "Låset går inte att låsa.", IssueSeverity.Medium, Version: 1);

    // Rätt hytt har haft samma fel fem dagar tidigare. Efter rättningen är problemet återkommande.
    [Fact]
    public async Task CorrectIssue_MovedToPlaceLoggedBefore_BecomesRecurring()
    {
        var issue = AddOpenIssueOnShip();
        _issues.AddEarlier(ShipId, CabinCategoryId, "hytt  7321", Now.AddDays(-5));

        await _service.CorrectIssueAsync(Anton, OpenShipIssueId, MoveToCabin7321, Now);

        Assert.True(issue.IsRecurring);

        // Frågan gällde den nya kategorin, 30 dagar bakåt från när problemet loggades och fram till dess,
        // och problemet självt var undantaget.
        var loggedAt = Now.AddHours(-1);
        Assert.Equal((ShipId, CabinCategoryId, loggedAt.AddDays(-Issue.RecurrenceWindowDays), loggedAt, issue.Id), Assert.Single(_issues.OtherLocationRequests));
    }

    // Problemet var märkt som återkommande på grund av fel hyttnummer. Rätt hytt har inte haft felet förut,
    // så märket tas bort.
    [Fact]
    public async Task CorrectIssue_MovedAwayFromPlaceLoggedBefore_IsNoLongerRecurring()
    {
        var issue = AddOpenIssueOnShip();
        issue.MarkAsRecurring();
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7312", Now.AddDays(-5));

        await _service.CorrectIssueAsync(Anton, OpenShipIssueId, MoveToCabin7321, Now);

        Assert.False(issue.IsRecurring);
        Assert.Equal(1, _issues.SaveCount);
    }

    // Byts kategorin räknas det om mot den nya kategorin. Samma plats i butikskategorin har loggats förut.
    [Fact]
    public async Task CorrectIssue_CategoryChangedToOneLoggedBeforeAtSamePlace_BecomesRecurring()
    {
        var issue = AddOpenIssueOnShip();
        _issues.AddEarlier(ShipId, ShopCategoryId, "Hytt 7312", Now.AddDays(-2));
        var changeCategory = new CorrectIssueRequest(ShopCategoryId, "Hytt 7312", "Låset går inte att låsa.", IssueSeverity.Medium, Version: 1);

        await _service.CorrectIssueAsync(Anton, OpenShipIssueId, changeCategory, Now);

        Assert.True(issue.IsRecurring);
    }

    // Fönstret räknas från när problemet loggades. Det som loggades tidigare än 30 dagar före,
    // eller efter problemet, räknas inte.
    [Fact]
    public async Task CorrectIssue_SamePlaceOnlyOutsideWindow_IsNotRecurring()
    {
        var issue = AddOpenIssueOnShip();
        var loggedAt = Now.AddHours(-1);
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7321", loggedAt.AddDays(-Issue.RecurrenceWindowDays).AddMinutes(-1));
        _issues.AddEarlier(ShipId, CabinCategoryId, "Hytt 7321", loggedAt.AddMinutes(10));
        // Terminalen har samma plats inom fönstret, men det är en annan arbetsplats.
        _issues.AddEarlier(TerminalId, CabinCategoryId, "Hytt 7321", loggedAt.AddDays(-1));

        await _service.CorrectIssueAsync(Anton, OpenShipIssueId, MoveToCabin7321, Now);

        Assert.False(issue.IsRecurring);
    }

    // Rättas bara svårighetsgraden eller beskrivningen ställs ingen fråga, och märket står kvar som det var.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CorrectIssue_OnlySeverityAndDescriptionChanged_KeepsRecurringAndAsksNothing(bool wasRecurring)
    {
        var issue = AddOpenIssueOnShip();
        if (wasRecurring)
        {
            issue.MarkAsRecurring();
        }

        var sameplace = new CorrectIssueRequest(CabinCategoryId, "Hytt 7312", "Låset har lossnat helt.", IssueSeverity.High, Version: 1);
        await _service.CorrectIssueAsync(Anton, OpenShipIssueId, sameplace, Now);

        Assert.Equal(wasRecurring, issue.IsRecurring);
        Assert.Empty(_issues.OtherLocationRequests);
        Assert.Equal(1, _issues.SaveCount);
    }

    // Den som nekas orsakar ingen fråga om tidigare platser.
    [Fact]
    public async Task CorrectIssue_Forbidden_NeverAsksAboutOtherLocations()
    {
        AddOpenIssueOnShip();

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CorrectIssueAsync(KollegaOnShip, OpenShipIssueId, MoveToCabin7321, Now));

        Assert.Empty(_issues.OtherLocationRequests);
    }

    // Låtsasversion av IShiftRepository. Den håller skiften i en lista och skriver upp varje fråga.
    private class FakeShiftRepository : IShiftRepository
    {
        private readonly List<Shift> _shifts = new();

        // Varje fråga om skiftet vid en tidpunkt, så att ett test kan visa vad som frågades efter, eller att ingen fråga ställdes.
        public List<(int WorkplaceId, DateTime AtUtc)> Requests { get; } = new();

        public void Add(Shift shift) => _shifts.Add(shift);

        // Samma regel som det riktiga repositoryt: skiftet på arbetsplatsen som pågick vid tidpunkten.
        public Task<Shift?> GetAtAsync(int workplaceId, DateTime atUtc)
        {
            Requests.Add((workplaceId, atUtc));
            return Task.FromResult(_shifts.FirstOrDefault(shift => shift.WorkplaceId == workplaceId && shift.IsOngoingAt(atUtc)));
        }

        // De andra metoderna i kontraktet används inte av IssueService. Anropas de ändå ska testet falla.
        public Task<Serviceloggen.Application.Shifts.OngoingShift?> GetOngoingForLeaderAsync(int shiftLeaderId, DateTime utcNow) => throw new NotSupportedException();

        public Task<Shift?> GetByIdAsync(int shiftId) => throw new NotSupportedException();

        public Task<int?> GetNextShiftIdAsync(int workplaceId, DateTime fromUtc) => throw new NotSupportedException();
    }

    // Låtsasversion av ICategoryRepository med två kategorier, Hytt och Butik.
    private class FakeCategoryRepository : ICategoryRepository
    {
        public Task<IReadOnlyList<CategoryItem>> GetAllAsync()
        {
            IReadOnlyList<CategoryItem> list = new List<CategoryItem> { new(CabinCategoryId, "Hytt"), new(ShopCategoryId, "Butik") };
            return Task.FromResult(list);
        }

        public Task<bool> ExistsAsync(int categoryId)
        {
            return Task.FromResult(categoryId is CabinCategoryId or ShopCategoryId);
        }
    }

    // Låtsasversion av IWorkplaceRepository. Den håller reda på vilka arbetsplatser som ligger på
    // en rutt som en viss användare ansvarar för, och skriver upp varje fråga om det.
    private class FakeWorkplaceRepository : IWorkplaceRepository
    {
        private readonly HashSet<(int WorkplaceId, int UserId)> _managed = new();

        // Varje uppslag skrivs upp här, så att ett test kan visa att kopplingen aldrig kontrollerades.
        public List<(int WorkplaceId, int UserId)> RouteChecks { get; } = new();

        public void AddManagedWorkplace(int workplaceId, int userId)
        {
            _managed.Add((workplaceId, userId));
        }

        public Task<bool> IsOnRouteManagedByAsync(int workplaceId, int userId)
        {
            RouteChecks.Add((workplaceId, userId));
            return Task.FromResult(_managed.Contains((workplaceId, userId)));
        }

        // Arbetsplatserna som finns: fartyget och terminalen. Varje fråga om en arbetsplats finns skrivs upp.
        public HashSet<int> Existing { get; } = new() { ShipId, TerminalId };

        public List<int> ExistsChecks { get; } = new();

        public Task<bool> ExistsAsync(int workplaceId)
        {
            ExistsChecks.Add(workplaceId);
            return Task.FromResult(Existing.Contains(workplaceId));
        }

        // Arbetsplatser som testerna har lagt in, med sin pågående avgång om de har någon.
        private readonly Dictionary<int, WorkplaceOverview> _overviews = new();

        // Varje uppslag av en arbetsplats skrivs upp här, med tiden som skickades in.
        public List<(int WorkplaceId, DateTime UtcNow)> OverviewRequests { get; } = new();

        public void AddOverview(WorkplaceOverview overview)
        {
            _overviews[overview.Id] = overview;
        }

        public Task<WorkplaceOverview?> GetOverviewAsync(int workplaceId, DateTime utcNow)
        {
            OverviewRequests.Add((workplaceId, utcNow));
            return Task.FromResult(_overviews.GetValueOrDefault(workplaceId));
        }

        public Task<IReadOnlyList<WorkplaceSummary>> GetManagedByAsync(int userId)
        {
            throw new NotSupportedException("Används inte av IssueService.");
        }

        public Task<IReadOnlyList<WorkplaceSummary>> GetAllAsync()
        {
            throw new NotSupportedException("Används inte av IssueService.");
        }
    }

    // Låtsasversion av IIssueRepository. Den håller problemen i minnet, per arbetsplats,
    // och skriver upp vilka arbetsplatser någon har frågat efter.
    private class FakeIssueRepository : IIssueRepository
    {
        private readonly Dictionary<int, List<OpenIssueItem>> _byWorkplace = new();

        // Varje anrop skrivs upp här, så att ett test kan visa att repositoryt aldrig anropades.
        public List<int> RequestedWorkplaceIds { get; } = new();

        public void Add(int workplaceId, OpenIssueItem item)
        {
            if (!_byWorkplace.ContainsKey(workplaceId))
            {
                _byWorkplace[workplaceId] = new List<OpenIssueItem>();
            }

            _byWorkplace[workplaceId].Add(item);
        }

        public Task<IReadOnlyList<OpenIssueItem>> GetOpenByWorkplaceAsync(int workplaceId)
        {
            RequestedWorkplaceIds.Add(workplaceId);

            IReadOnlyList<OpenIssueItem> result = _byWorkplace.TryGetValue(workplaceId, out var items)
                ? items
                : new List<OpenIssueItem>();

            // Task.FromResult gör ett färdigt svar av ett värde, eftersom här inte finns något att vänta på.
            return Task.FromResult(result);
        }

        // Enskilda problem som testerna har lagt in, med problemets id som nyckel.
        private readonly Dictionary<int, IssueDetails> _details = new();

        // Varje uppslag av ett enskilt problem skrivs upp här.
        public List<int> RequestedIssueIds { get; } = new();

        public void AddDetails(IssueDetails details)
        {
            _details[details.Id] = details;
        }

        public Task<IssueDetails?> GetDetailsAsync(int issueId)
        {
            RequestedIssueIds.Add(issueId);

            // Finns inget problem med det id:t blir svaret null, precis som i det riktiga repositoryt.
            return Task.FromResult(_details.GetValueOrDefault(issueId));
        }

        // Tidigare loggade problem som testerna har lagt in, för regeln om återkommande problem.
        private readonly List<(int WorkplaceId, int CategoryId, string Location, DateTime CreatedAt)> _earlier = new();

        // Varje fråga om tidigare platser skrivs upp här, med tidsgränsen som skickades in.
        public List<(int WorkplaceId, int CategoryId, DateTime SinceUtc)> LocationRequests { get; } = new();

        public void AddEarlier(int workplaceId, int categoryId, string location, DateTime createdAt)
        {
            _earlier.Add((workplaceId, categoryId, location, createdAt));
        }

        // Filtrerar på samma sätt som det riktiga repositoryt: arbetsplats, kategori och tidsgräns.
        public Task<IReadOnlyList<string>> GetLocationsLoggedSinceAsync(int workplaceId, int categoryId, DateTime sinceUtc)
        {
            LocationRequests.Add((workplaceId, categoryId, sinceUtc));

            IReadOnlyList<string> result = _earlier
                .Where(row => row.WorkplaceId == workplaceId && row.CategoryId == categoryId && row.CreatedAt >= sinceUtc)
                .Select(row => row.Location)
                .ToList();

            return Task.FromResult(result);
        }

        // Varje fråga om platser mellan två tidpunkter skrivs upp här, med gränserna som skickades in.
        public List<(int WorkplaceId, int CategoryId, DateTime FromUtc, DateTime ToUtc)> BetweenRequests { get; } = new();

        // Använder samma inlagda problem som metoden ovan, med en övre gräns också. Båda gränserna är inräknade.
        public Task<IReadOnlyList<string>> GetLocationsLoggedBetweenAsync(int workplaceId, int categoryId, DateTime fromUtc, DateTime toUtc)
        {
            BetweenRequests.Add((workplaceId, categoryId, fromUtc, toUtc));

            IReadOnlyList<string> result = _earlier
                .Where(row => row.WorkplaceId == workplaceId && row.CategoryId == categoryId && row.CreatedAt >= fromUtc && row.CreatedAt <= toUtc)
                .Select(row => row.Location)
                .ToList();

            return Task.FromResult(result);
        }

        // Varje fråga om andra problems platser, från omräkningen efter en rättning (US-1.8).
        public List<(int WorkplaceId, int CategoryId, DateTime FromUtc, DateTime ToUtc, int ExceptIssueId)> OtherLocationRequests { get; } = new();

        // Använder samma inlagda problem som metoderna ovan. De inlagda raderna är alltid andra problem
        // än det som rättas, så exceptIssueId skrivs bara upp. Att det riktiga repositoryt hoppar över
        // problemets egen rad bevisas mot en riktig databas i IssueRepositoryTests.
        public Task<IReadOnlyList<string>> GetOtherLocationsLoggedBetweenAsync(int workplaceId, int categoryId, DateTime fromUtc, DateTime toUtc, int exceptIssueId)
        {
            OtherLocationRequests.Add((workplaceId, categoryId, fromUtc, toUtc, exceptIssueId));

            IReadOnlyList<string> result = _earlier
                .Where(row => row.WorkplaceId == workplaceId && row.CategoryId == categoryId && row.CreatedAt >= fromUtc && row.CreatedAt <= toUtc)
                .Select(row => row.Location)
                .ToList();

            return Task.FromResult(result);
        }

        // Träffarna som sökningen i arkivet lämnar tillbaka (US-3.3). Vad som matchar bestäms här av testet.
        // Den riktiga sökningen ligger i frågan mot databasen och bevisas av integrationstesterna.
        public List<ClosedIssueItem> SearchResult { get; } = new();

        // Varje sökning skrivs upp, så att ett test kan visa vad som skickades vidare, eller att ingen sökning gjordes.
        public List<(int WorkplaceId, IReadOnlyList<string> Words, DateTime? ClosedFromUtc, int Limit)> SearchRequests { get; } = new();

        public Task<IReadOnlyList<ClosedIssueItem>> SearchClosedAsync(int workplaceId, IReadOnlyList<string> words, DateTime? closedFromUtc, int limit)
        {
            SearchRequests.Add((workplaceId, words, closedFromUtc, limit));
            return Task.FromResult<IReadOnlyList<ClosedIssueItem>>(SearchResult);
        }

        // Öppna problem som testerna har lagt in för dubblettvarningen (US-1.3), med arbetsplats och kategori.
        // De hålls skilda från listan överst i klassen, så att testerna för listan inte påverkas.
        private readonly List<(int WorkplaceId, int CategoryId, OpenIssueItem Item)> _openInCategory = new();

        // Varje fråga om öppna problem i en kategori skrivs upp här.
        public List<(int WorkplaceId, int CategoryId)> OpenInCategoryRequests { get; } = new();

        public void AddOpenInCategory(int workplaceId, int categoryId, OpenIssueItem item)
        {
            _openInCategory.Add((workplaceId, categoryId, item));
        }

        // Filtrerar på samma sätt som det riktiga repositoryt: arbetsplats och kategori. Ordningen är den de lades in i.
        public Task<IReadOnlyList<OpenIssueItem>> GetOpenInCategoryAsync(int workplaceId, int categoryId)
        {
            OpenInCategoryRequests.Add((workplaceId, categoryId));

            IReadOnlyList<OpenIssueItem> result = _openInCategory
                .Where(row => row.WorkplaceId == workplaceId && row.CategoryId == categoryId)
                .Select(row => row.Item)
                .ToList();

            return Task.FromResult(result);
        }

        // Problem som har sparats genom AddAsync, så att ett test kan se vad som sparades, eller att inget sparades.
        // Problem som redan "finns i databasen", för testerna som kommenterar. Nyckeln är problemets id.
        private readonly Dictionary<int, Issue> _existing = new();

        // Räknar hur många gånger ändringar har sparats, så att ett test kan visa att inget sparades.
        public int SaveCount { get; private set; }

        public void AddExisting(int issueId, Issue issue)
        {
            _existing[issueId] = issue;
        }

        public Task<Issue?> GetByIdAsync(int issueId)
        {
            return Task.FromResult(_existing.GetValueOrDefault(issueId));
        }

        public Task SaveChangesAsync()
        {
            SaveCount++;
            return Task.CompletedTask;
        }

        public List<Issue> Added { get; } = new();

        public Task AddAsync(Issue issue)
        {
            Added.Add(issue);
            return Task.CompletedTask;
        }
    }
}
