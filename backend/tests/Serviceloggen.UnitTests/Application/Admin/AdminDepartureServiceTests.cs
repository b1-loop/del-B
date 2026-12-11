using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Admin;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.UnitTests.Application.Admin;

// Enhetstester för AdminDepartureService (#49). De kör utan databas, med ett låtsasrepository längst ner.
// Uppställningen: fartyget (id 1) går på "Testrutt" (id 7) och har redan en avgång i morgon 08:00–12:00.
// Arbetsplats 2 är en terminal. Klockan är 2026-12-10 20:00.
public class AdminDepartureServiceTests
{
    private const int ShipId = 1;
    private const int TerminalId = 2;

    private static readonly DateTime Now = new(2026, 12, 10, 20, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime ExistingDeparts = new(2026, 12, 11, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime ExistingArrives = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CurrentUser Admin = new(1, UserRole.Admin, WorkplaceId: null);

    private readonly FakeAdminDepartureRepository _repository = new();
    private readonly AdminDepartureService _service;

    public AdminDepartureServiceTests()
    {
        _service = new AdminDepartureService(_repository);
        _repository.Departures.Add(new Departure(7, ShipId, ExistingDeparts, ExistingArrives, "abcd2345"));
    }

    private static CreateDepartureRequest Request(int hoursFromExistingStart, int lengthInHours, int? shipId = ShipId) =>
        new(shipId, ExistingDeparts.AddHours(hoursFromExistingStart), ExistingDeparts.AddHours(hoursFromExistingStart + lengthInHours));

    // ---- Första kriteriet: admin lägger in en avgång ----

    [Fact]
    public async Task Create_AdminWithValidDeparture_SavesItOnTheShipsRouteWithANewCode()
    {
        var created = await _service.CreateAsync(Admin, Request(hoursFromExistingStart: 10, lengthInHours: 4), Now);

        var saved = _repository.Departures.Last();
        Assert.Equal(ShipId, saved.ShipId);
        Assert.Equal(7, saved.RouteId);
        Assert.Equal(ExistingDeparts.AddHours(10), saved.DepartsAt);
        Assert.Equal(ExistingDeparts.AddHours(14), saved.ArrivesAt);
        Assert.True(Departure.IsPublicCode(saved.PublicCode));
        Assert.NotEqual("abcd2345", saved.PublicCode);

        Assert.Equal("M/S Test", created.ShipName);
        Assert.Equal("Testrutt", created.RouteName);
        Assert.Equal(saved.PublicCode, created.PublicCode);
    }

    // Den inlagda avgången "syns som pågående när tiden är inne": samma regel som startsidan använder.
    [Fact]
    public async Task Create_TheNewDepartureIsOngoingWhenItsTimeComes()
    {
        await _service.CreateAsync(Admin, Request(hoursFromExistingStart: 10, lengthInHours: 4), Now);

        var saved = _repository.Departures.Last();
        Assert.False(saved.IsOngoingAt(Now));
        Assert.True(saved.IsOngoingAt(ExistingDeparts.AddHours(11)));
    }

    // En tid med tidszon räknas om till UTC innan den sparas.
    [Fact]
    public async Task Create_TimesWithTimeZone_AreStoredInUtc()
    {
        var departsLocal = ExistingDeparts.AddHours(10).ToLocalTime();
        var arrivesLocal = ExistingDeparts.AddHours(14).ToLocalTime();

        await _service.CreateAsync(Admin, new CreateDepartureRequest(ShipId, departsLocal, arrivesLocal), Now);

        var saved = _repository.Departures.Last();
        Assert.Equal(DateTimeKind.Utc, saved.DepartsAt.Kind);
        Assert.Equal(ExistingDeparts.AddHours(10), saved.DepartsAt);
    }

    // ---- Fjärde kriteriet: bara admin ----

    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    [InlineData(UserRole.RouteManager)]
    public async Task EveryMethod_AnyRoleButAdmin_ThrowsForbiddenAndSavesNothing(UserRole role)
    {
        var user = new CurrentUser(20, role, WorkplaceId: role == UserRole.RouteManager ? null : ShipId);

        var create = await Assert.ThrowsAsync<ForbiddenException>(() => _service.CreateAsync(user, Request(10, 4), Now));
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetShipsAsync(user));
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetCurrentAndUpcomingAsync(user, Now));

        Assert.Equal(AdminDepartureService.OnlyAdmin, create.Message);
        Assert.Single(_repository.Departures);
    }

    // Fel roll nekas på rollen, även när anropet dessutom är ogiltigt, och utan att databasen tillfrågas.
    [Fact]
    public async Task Create_ShiftLeaderWithInvalidRequest_ThrowsForbiddenNotDomainException()
    {
        var shiftLeader = new CurrentUser(20, UserRole.ShiftLeader, WorkplaceId: ShipId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CreateAsync(shiftLeader, new CreateDepartureRequest(null, null, null), Now));

        Assert.Equal(0, _repository.Questions);
    }

    // ---- Andra kriteriet: det som inte går att lägga in ----

    [Fact]
    public async Task Create_WithoutShip_ThrowsDomainException()
    {
        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.CreateAsync(Admin, Request(10, 4, shipId: null), Now));

        Assert.Equal(AdminDepartureService.ShipRequired, exception.Message);
    }

    // En terminal har inga avgångar, och en arbetsplats som inte finns ger samma fel.
    [Theory]
    [InlineData(TerminalId)]
    [InlineData(9999)]
    public async Task Create_TerminalOrUnknownWorkplace_ThrowsDomainExceptionAndSavesNothing(int workplaceId)
    {
        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.CreateAsync(Admin, Request(10, 4, workplaceId), Now));

        Assert.Equal(AdminDepartureService.ShipRequired, exception.Message);
        Assert.Single(_repository.Departures);
    }

    [Fact]
    public async Task Create_WithoutTimes_ThrowsDomainException()
    {
        var exception = await Assert.ThrowsAsync<DomainException>(
            () => _service.CreateAsync(Admin, new CreateDepartureRequest(ShipId, ExistingDeparts.AddHours(10), null), Now));

        Assert.Equal(AdminDepartureService.TimesRequired, exception.Message);
    }

    // Ankomsten måste ligga efter avgången. Samma ögonblick räcker inte.
    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public async Task Create_ArrivalNotAfterDeparture_ThrowsDomainException(int lengthInHours)
    {
        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.CreateAsync(Admin, Request(10, lengthInHours), Now));

        Assert.Equal(AdminDepartureService.ArrivalMustBeLater, exception.Message);
        Assert.Single(_repository.Departures);
    }

    // En avgång som redan har gått, eller som går just nu, läggs inte in.
    [Theory]
    [InlineData(-60)]
    [InlineData(0)]
    public async Task Create_DepartureNotInTheFuture_ThrowsDomainException(int minutesFromNow)
    {
        var request = new CreateDepartureRequest(ShipId, Now.AddMinutes(minutesFromNow), Now.AddHours(5));

        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.CreateAsync(Admin, request, Now));

        Assert.Equal(AdminDepartureService.DepartureMustBeInTheFuture, exception.Message);
    }

    // En tid utan tidszon går inte att tolka säkert och nekas.
    [Fact]
    public async Task Create_TimesWithoutTimeZone_ThrowsDomainException()
    {
        var unspecified = DateTime.SpecifyKind(ExistingDeparts.AddHours(10), DateTimeKind.Unspecified);

        var exception = await Assert.ThrowsAsync<DomainException>(
            () => _service.CreateAsync(Admin, new CreateDepartureRequest(ShipId, unspecified, unspecified.AddHours(4)), Now));

        Assert.Equal(AdminDepartureService.TimesNeedTimeZone, exception.Message);
    }

    // Fartyget har redan en avgång 08:00–12:00. Allt som går in i den tiden nekas.
    // Talen är timmar från 08:00 och resans längd.
    [Theory]
    [InlineData(0, 4)]    // exakt samma tid
    [InlineData(1, 2)]    // helt inuti
    [InlineData(-2, 3)]   // börjar före och slutar inuti
    [InlineData(3, 5)]    // börjar inuti och slutar efter
    [InlineData(-2, 10)]  // omsluter hela
    public async Task Create_OverlappingAnotherDepartureOfTheShip_ThrowsConflictAndSavesNothing(int hoursFromExistingStart, int lengthInHours)
    {
        var exception = await Assert.ThrowsAsync<ConflictException>(() => _service.CreateAsync(Admin, Request(hoursFromExistingStart, lengthInHours), Now));

        Assert.Equal(AdminDepartureService.Overlapping, exception.Message);
        Assert.Single(_repository.Departures);
    }

    // En avgång som börjar precis när den förra kommer fram, eller slutar precis när nästa går, är tillåten.
    [Theory]
    [InlineData(4, 3)]
    [InlineData(-3, 3)]
    public async Task Create_DirectlyBeforeOrAfterAnotherDeparture_IsAllowed(int hoursFromExistingStart, int lengthInHours)
    {
        await _service.CreateAsync(Admin, Request(hoursFromExistingStart, lengthInHours), Now);

        Assert.Equal(2, _repository.Departures.Count);
    }

    // Ett annat fartyg får ha en avgång samma tid.
    [Fact]
    public async Task Create_SameTimeOnAnotherShip_IsAllowed()
    {
        await _service.CreateAsync(Admin, Request(0, 4, shipId: 3), Now);

        Assert.Equal(2, _repository.Departures.Count);
    }

    // ---- Tredje kriteriet: listan ----

    [Fact]
    public async Task GetCurrentAndUpcoming_Admin_GetsTheList()
    {
        var list = await _service.GetCurrentAndUpcomingAsync(Admin, Now);

        var only = Assert.Single(list);
        Assert.Equal(ExistingDeparts, only.DepartsAt);
        Assert.Equal("M/S Test", only.ShipName);
    }

    [Fact]
    public async Task GetShips_Admin_GetsShipsButNoTerminals()
    {
        var ships = await _service.GetShipsAsync(Admin);

        Assert.Equal([ShipId, 3], ships.Select(ship => ship.Id));
    }

    // Ett låtsasrepository ("fake"): håller fartyg och avgångar i minnet och räknar hur många frågor som ställs.
    private sealed class FakeAdminDepartureRepository : IAdminDepartureRepository
    {
        private static readonly List<AdminShip> Ships = [new(ShipId, "M/S Test", 7, "Testrutt"), new(3, "M/S Test Två", 7, "Testrutt")];

        public List<Departure> Departures { get; } = [];
        public int Questions { get; private set; }

        public Task<IReadOnlyList<AdminShip>> GetShipsAsync()
        {
            Questions++;
            return Task.FromResult<IReadOnlyList<AdminShip>>(Ships);
        }

        // Terminalen (id 2) finns inte i listan med fartyg, så den ger null precis som en okänd arbetsplats.
        public Task<AdminShip?> GetShipAsync(int workplaceId)
        {
            Questions++;
            return Task.FromResult(Ships.SingleOrDefault(ship => ship.Id == workplaceId));
        }

        public Task<IReadOnlyList<Departure>> GetByShipEndingAfterAsync(int shipId, DateTime utc)
        {
            Questions++;
            IReadOnlyList<Departure> result = Departures.Where(departure => departure.ShipId == shipId && departure.ArrivesAt > utc).ToList();
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<AdminDeparture>> GetEndingAfterAsync(DateTime utc)
        {
            Questions++;
            IReadOnlyList<AdminDeparture> result = Departures
                .Where(departure => departure.ArrivesAt > utc)
                .OrderBy(departure => departure.DepartsAt)
                .Select(departure => new AdminDeparture(departure.Id, Ships.Single(ship => ship.Id == departure.ShipId).Name, "Testrutt", departure.DepartsAt, departure.ArrivesAt, departure.PublicCode))
                .ToList();
            return Task.FromResult(result);
        }

        public Task AddAsync(Departure departure)
        {
            Departures.Add(departure);
            return Task.CompletedTask;
        }
    }
}