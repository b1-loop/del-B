using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Messages;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.UnitTests.Application.Messages;

// Enhetstester för PassengerMessageService (US-4.1, MB-5). De kör utan databas, med ett låtsasrepository längst ner.
// Uppställningen: Anton (id 8) är skiftledare på fartyget (arbetsplats 1). Fartyget har en avgång som
// pågår 18:45–09:15, och klockan är 20:00. Ett annat fartyg (arbetsplats 3) har en egen avgång samma tid.
public class PassengerMessageServiceTests
{
    private const int ShipId = 1;
    private const int OtherShipId = 3;
    private const int OngoingDepartureId = 50;
    private const int OtherShipDepartureId = 51;
    private const int EndedDepartureId = 52;
    private const int UpcomingDepartureId = 53;

    private static readonly DateTime DepartsAt = new(2026, 12, 10, 18, 45, 0, DateTimeKind.Utc);
    private static readonly DateTime ArrivesAt = new(2026, 12, 11, 9, 15, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = new(2026, 12, 10, 20, 0, 0, DateTimeKind.Utc);

    private static readonly CurrentUser Anton = new(8, UserRole.ShiftLeader, WorkplaceId: ShipId);
    private static readonly SendPassengerMessageRequest ValidRequest = new("Restaurangen stänger 21:00 ikväll.", MessageDuration.OneHour);

    private readonly FakePassengerMessageRepository _messages = new();
    private readonly PassengerMessageService _service;

    public PassengerMessageServiceTests()
    {
        _service = new PassengerMessageService(_messages);

        _messages.AddDeparture(OngoingDepartureId, new Departure(1, ShipId, DepartsAt, ArrivesAt, "abcd2345"));
        _messages.AddDeparture(OtherShipDepartureId, new Departure(1, OtherShipId, DepartsAt, ArrivesAt, "efgh2345"));
        _messages.AddDeparture(EndedDepartureId, new Departure(1, ShipId, DepartsAt.AddDays(-1), ArrivesAt.AddDays(-1), "jkmn2345"));
        _messages.AddDeparture(UpcomingDepartureId, new Departure(1, ShipId, DepartsAt.AddDays(1), ArrivesAt.AddDays(1), "pqrs2345"));
    }

    // ---- US-4.1, första kriteriet: skiftledaren skickar ett meddelande på sin pågående avgång ----

    [Fact]
    public async Task Send_ShiftLeaderOnOngoingDeparture_SavesTheMessage()
    {
        var sent = await _service.SendAsync(Anton, OngoingDepartureId, ValidRequest, Now);

        var saved = Assert.Single(_messages.Saved);
        Assert.Equal("Restaurangen stänger 21:00 ikväll.", saved.Text);
        Assert.Equal(Now, saved.CreatedAt);
        Assert.Equal(Now.AddHours(1), saved.VisibleUntil);
        Assert.False(saved.Removed);

        // Kvittot har tiden och avgångens publika kod, så att appen kan länka till passagerarsidan.
        Assert.Equal(Now.AddHours(1), sent.VisibleUntil);
        Assert.Equal("abcd2345", sent.PublicCode);
    }

    // Vem som skickade och vilken avgång det gäller kommer från token och adressen, aldrig från anropets kropp.
    [Fact]
    public async Task Send_TakesTheSenderFromTheTokenAndTheDepartureFromTheAddress()
    {
        await _service.SendAsync(Anton, OngoingDepartureId, ValidRequest, Now);

        var saved = Assert.Single(_messages.Saved);
        Assert.Equal(Anton.Id, saved.CreatedById);
        Assert.Equal(OngoingDepartureId, saved.DepartureId);
    }

    // ---- Behörighet (behörighetsmatrisen, KF-1, MB-5) ----

    // MB-5: personal får inte skicka. Inte heller ruttansvarig eller admin.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.RouteManager)]
    [InlineData(UserRole.Admin)]
    public async Task Send_AnyRoleButShiftLeader_ThrowsForbiddenAndSavesNothing(UserRole role)
    {
        var user = new CurrentUser(20, role, WorkplaceId: role == UserRole.Staff ? ShipId : null);

        var exception = await Assert.ThrowsAsync<ForbiddenException>(() => _service.SendAsync(user, OngoingDepartureId, ValidRequest, Now));

        Assert.Equal(PassengerMessageService.OnlyShiftLeaders, exception.Message);
        Assert.Empty(_messages.Saved);
    }

    // Personal nekas på rollen innan något hämtas, även om meddelandet dessutom är ogiltigt.
    // Svaret ska vara "du får inte", inte en ledtråd om vad som var fel i texten.
    [Fact]
    public async Task Send_StaffWithInvalidMessage_ThrowsForbiddenNotDomainException()
    {
        var staff = new CurrentUser(20, UserRole.Staff, WorkplaceId: ShipId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.SendAsync(staff, OngoingDepartureId, new SendPassengerMessageRequest("", null), Now));

        Assert.Empty(_messages.DepartureRequests);
    }

    // En skiftledare får bara skicka på sitt eget fartygs avgång. En avgång som inte finns ger exakt samma nej.
    [Theory]
    [InlineData(OtherShipDepartureId)]
    [InlineData(9999)]
    public async Task Send_AnotherShipsDepartureOrOneThatDoesNotExist_ThrowsTheSameForbidden(int departureId)
    {
        var exception = await Assert.ThrowsAsync<ForbiddenException>(() => _service.SendAsync(Anton, departureId, ValidRequest, Now));

        Assert.Equal(PassengerMessageService.NotYourDeparture, exception.Message);
        Assert.Empty(_messages.Saved);
    }

    // En skiftledare i terminalen har ingen avgång och kan inte skicka på fartygets.
    [Fact]
    public async Task Send_ShiftLeaderInTheTerminal_ThrowsForbidden()
    {
        var terminalLeader = new CurrentUser(21, UserRole.ShiftLeader, WorkplaceId: 2);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.SendAsync(terminalLeader, OngoingDepartureId, ValidRequest, Now));
    }

    // ---- Avgången måste pågå ----

    [Theory]
    [InlineData(EndedDepartureId)]
    [InlineData(UpcomingDepartureId)]
    public async Task Send_DepartureThatIsNotOngoing_ThrowsDomainException(int departureId)
    {
        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.SendAsync(Anton, departureId, ValidRequest, Now));

        Assert.Equal(PassengerMessageService.DepartureNotOngoing, exception.Message);
        Assert.Empty(_messages.Saved);
    }

    // ---- US-4.1, andra kriteriet, och MB-5: tomt eller för långt sparas inte, och användaren får veta varför ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Send_EmptyText_ThrowsDomainExceptionAndSavesNothing(string? text)
    {
        var exception = await Assert.ThrowsAsync<DomainException>(
            () => _service.SendAsync(Anton, OngoingDepartureId, new SendPassengerMessageRequest(text, MessageDuration.OneHour), Now));

        Assert.Equal(PassengerMessage.TextRequired, exception.Message);
        Assert.Empty(_messages.Saved);
    }

    [Fact]
    public async Task Send_TextOfTwoHundredAndOneCharacters_ThrowsDomainExceptionAndSavesNothing()
    {
        var request = new SendPassengerMessageRequest(new string('a', 201), MessageDuration.OneHour);

        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.SendAsync(Anton, OngoingDepartureId, request, Now));

        Assert.Equal("Meddelandet får vara högst 200 tecken.", exception.Message);
        Assert.Empty(_messages.Saved);
    }

    [Fact]
    public async Task Send_WithoutADuration_ThrowsDomainException()
    {
        var request = new SendPassengerMessageRequest("Butiken är stängd.", VisibleFor: null);

        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.SendAsync(Anton, OngoingDepartureId, request, Now));

        Assert.Equal(PassengerMessageService.DurationRequired, exception.Message);
    }

    // ---- Hur länge meddelandet visas (UC-6 steg 3) ----

    // Klockan är 20:00 och fartyget kommer fram 09:15 nästa dag, så alla val ryms före ankomsten.
    [Theory]
    [InlineData(MessageDuration.ThirtyMinutes, 30)]
    [InlineData(MessageDuration.OneHour, 60)]
    [InlineData(MessageDuration.TwoHours, 120)]
    public void VisibleUntil_FixedChoice_IsThatLongFromNow(MessageDuration duration, int minutes)
    {
        Assert.Equal(Now.AddMinutes(minutes), PassengerMessageService.VisibleUntil(duration, Now, ArrivesAt));
    }

    [Fact]
    public void VisibleUntil_UntilArrival_IsTheArrivalTime()
    {
        Assert.Equal(ArrivesAt, PassengerMessageService.VisibleUntil(MessageDuration.UntilArrival, Now, ArrivesAt));
    }

    // Ett meddelande visas aldrig längre än till ankomsten. Med 45 minuter kvar blir två timmar till 45 minuter.
    [Fact]
    public void VisibleUntil_ChoiceLongerThanTheTimeLeft_StopsAtArrival()
    {
        var lateInTheTrip = ArrivesAt.AddMinutes(-45);

        Assert.Equal(ArrivesAt, PassengerMessageService.VisibleUntil(MessageDuration.TwoHours, lateInTheTrip, ArrivesAt));
        Assert.Equal(lateInTheTrip.AddMinutes(30), PassengerMessageService.VisibleUntil(MessageDuration.ThirtyMinutes, lateInTheTrip, ArrivesAt));
    }

    // Ett tal som inte motsvarar något av valen nekas.
    [Fact]
    public void VisibleUntil_UnknownChoice_ThrowsDomainException()
    {
        Assert.Throws<DomainException>(() => PassengerMessageService.VisibleUntil((MessageDuration)99, Now, ArrivesAt));
    }

    // Ett låtsasrepository ("fake"): håller avgångar och sparade meddelanden i minnet,
    // och skriver upp vilka avgångar som har efterfrågats.
    private sealed class FakePassengerMessageRepository : IPassengerMessageRepository
    {
        private readonly Dictionary<int, Departure> _departures = new();

        public List<PassengerMessage> Saved { get; } = [];
        public List<int> DepartureRequests { get; } = [];

        // Avgångens id sätts av databasen i verkligheten. Här sätts det med reflektion, eftersom Id har "private set".
        public void AddDeparture(int id, Departure departure)
        {
            typeof(Departure).GetProperty(nameof(Departure.Id))!.SetValue(departure, id);
            _departures[id] = departure;
        }

        public Task<Departure?> GetDepartureAsync(int departureId)
        {
            DepartureRequests.Add(departureId);
            return Task.FromResult(_departures.GetValueOrDefault(departureId));
        }

        public Task AddAsync(PassengerMessage message)
        {
            Saved.Add(message);
            return Task.CompletedTask;
        }
    }
}
