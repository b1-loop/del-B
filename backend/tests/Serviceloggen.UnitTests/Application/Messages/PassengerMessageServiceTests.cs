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

    // ---- US-4.2 och MB-4: det passagerarna ser ----

    // US-4.2, första kriteriet: aktiva meddelanden visas, nyast först, tillsammans med rutten och avgångstiden.
    [Fact]
    public async Task GetForPassengers_ShowsActiveMessagesNewestFirst()
    {
        await _service.SendAsync(Anton, OngoingDepartureId, new SendPassengerMessageRequest("Butiken på däck 7 är stängd.", MessageDuration.TwoHours), Now);
        await _service.SendAsync(Anton, OngoingDepartureId, new SendPassengerMessageRequest("Restaurangen stänger 21:00 ikväll.", MessageDuration.TwoHours), Now.AddMinutes(45));

        var page = await _service.GetForPassengersAsync("abcd2345", Now.AddMinutes(50));

        Assert.NotNull(page);
        Assert.Equal("Testrutt", page.RouteName);
        Assert.Equal(DepartsAt, page.DepartsAt);
        Assert.Equal(["Restaurangen stänger 21:00 ikväll.", "Butiken på däck 7 är stängd."], page.Messages.Select(message => message.Text));
        Assert.Equal(Now.AddMinutes(45), page.Messages[0].SentAt);
    }

    // US-4.2, andra kriteriet: ett meddelande som har gått ut visas inte längre. Exakt vid sluttiden är det borta.
    [Theory]
    [InlineData(59, 1)]
    [InlineData(60, 0)]
    [InlineData(61, 0)]
    public async Task GetForPassengers_ExpiredMessage_IsNotShown(int minutesAfterSending, int expectedCount)
    {
        await _service.SendAsync(Anton, OngoingDepartureId, ValidRequest, Now);

        var page = await _service.GetForPassengersAsync("abcd2345", Now.AddMinutes(minutesAfterSending));

        Assert.Equal(expectedCount, page!.Messages.Count);
    }

    // US-4.2, tredje kriteriet: en avgång utan meddelanden ger en tom lista, inte "hittades inte".
    [Fact]
    public async Task GetForPassengers_NoMessages_ReturnsAnEmptyList()
    {
        var page = await _service.GetForPassengersAsync("abcd2345", Now);

        Assert.NotNull(page);
        Assert.Empty(page.Messages);
    }

    // Ett annat fartygs meddelanden hör till en annan kod och visas inte här.
    [Fact]
    public async Task GetForPassengers_ShowsOnlyTheDeparturesOwnMessages()
    {
        await _service.SendAsync(Anton, OngoingDepartureId, ValidRequest, Now);

        var otherShipsPage = await _service.GetForPassengersAsync("efgh2345", Now);

        Assert.Empty(otherShipsPage!.Messages);
    }

    // MB-4: en kod som har rätt form men inte finns ger null, som API:t gör om till "Avgången hittades inte".
    [Fact]
    public async Task GetForPassengers_UnknownCode_ReturnsNull()
    {
        Assert.Null(await _service.GetForPassengersAsync("zzzz9999", Now));
    }

    // MB-4: påhittade värden avvisas utan att databasen tillfrågas. Stora bokstäver räknas inte som samma kod.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("ABCD2345")]
    [InlineData("abcd2345x")]
    [InlineData("abcd234%")]
    [InlineData("' OR 1=1")]
    public async Task GetForPassengers_SomethingThatIsNotACode_ReturnsNullWithoutAskingTheDatabase(string? code)
    {
        Assert.Null(await _service.GetForPassengersAsync(code, Now));
        Assert.Empty(_messages.CodeRequests);
    }

    // MB-4: svaret har bara det som står i läsmodellen. Testet läser av vilka fält som finns,
    // så att det blir rött om någon senare lägger till t.ex. avsändarens namn eller ett id.
    [Fact]
    public void PublicModels_ContainOnlyTextTimeRouteAndDeparture()
    {
        Assert.Equal(["SentAt", "Text"], typeof(PublicMessage).GetProperties().Select(property => property.Name).Order());
        Assert.Equal(["DepartsAt", "Messages", "RouteName"], typeof(PublicDepartureMessages).GetProperties().Select(property => property.Name).Order());
    }

    // ---- US-4.3: skiftledaren ser de aktiva meddelandena och tar bort ett ----

    private static readonly CurrentUser Maja = new(9, UserRole.ShiftLeader, WorkplaceId: ShipId);
    private static readonly CurrentUser OtherShipsLeader = new(30, UserRole.ShiftLeader, WorkplaceId: OtherShipId);

    // Listan har samma meddelanden som passagerarna ser, nyast först, med id och sluttid.
    [Fact]
    public async Task GetActive_ShiftLeader_SeesActiveMessagesNewestFirstWithIdAndEndTime()
    {
        await _service.SendAsync(Anton, OngoingDepartureId, new SendPassengerMessageRequest("Första.", MessageDuration.ThirtyMinutes), Now);
        var second = await _service.SendAsync(Anton, OngoingDepartureId, new SendPassengerMessageRequest("Andra.", MessageDuration.TwoHours), Now.AddMinutes(10));

        var list = await _service.GetActiveAsync(Anton, OngoingDepartureId, Now.AddMinutes(20));

        Assert.Equal(["Andra.", "Första."], list.Select(item => item.Text));
        Assert.Equal(second.Id, list[0].Id);
        Assert.Equal(Now.AddMinutes(10), list[0].SentAt);
        Assert.Equal(Now.AddMinutes(130), list[0].VisibleUntil);
    }

    // Ett meddelande som har gått ut står inte i listan.
    [Fact]
    public async Task GetActive_ExpiredMessage_IsNotListed()
    {
        await _service.SendAsync(Anton, OngoingDepartureId, new SendPassengerMessageRequest("Kort.", MessageDuration.ThirtyMinutes), Now);

        Assert.Empty(await _service.GetActiveAsync(Anton, OngoingDepartureId, Now.AddMinutes(30)));
    }

    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.RouteManager)]
    [InlineData(UserRole.Admin)]
    public async Task GetActive_AnyRoleButShiftLeader_ThrowsForbidden(UserRole role)
    {
        var user = new CurrentUser(20, role, WorkplaceId: role == UserRole.Staff ? ShipId : null);

        var exception = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetActiveAsync(user, OngoingDepartureId, Now));

        Assert.Equal(PassengerMessageService.OnlyShiftLeadersManage, exception.Message);
    }

    [Theory]
    [InlineData(OtherShipDepartureId)]
    [InlineData(9999)]
    public async Task GetActive_AnotherShipsDepartureOrOneThatDoesNotExist_ThrowsTheSameForbidden(int departureId)
    {
        var exception = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetActiveAsync(Anton, departureId, Now));

        Assert.Equal(PassengerMessageService.NotYourMessages, exception.Message);
    }

    // Kriteriet i US-4.3: efter "Ta bort" finns meddelandet inte kvar på den publika sidan. Det andra ligger kvar.
    [Fact]
    public async Task Remove_ShiftLeader_MessageDisappearsFromThePublicPage()
    {
        var wrong = await _service.SendAsync(Anton, OngoingDepartureId, new SendPassengerMessageRequest("Restaurangen stänger 21:00.", MessageDuration.TwoHours), Now);
        await _service.SendAsync(Anton, OngoingDepartureId, new SendPassengerMessageRequest("Butiken är stängd.", MessageDuration.TwoHours), Now);

        await _service.RemoveAsync(Anton, wrong.Id);

        var page = await _service.GetForPassengersAsync("abcd2345", Now.AddMinutes(5));
        Assert.Equal(["Butiken är stängd."], page!.Messages.Select(message => message.Text));
        Assert.Equal(1, _messages.SaveCount);

        // Raden finns kvar, märkt som borttagen. Ingenting raderas.
        Assert.Equal(2, _messages.Saved.Count);
        Assert.True(_messages.Saved.Single(message => message.Id == wrong.Id).Removed);
    }

    // Det borttagna står inte heller kvar i skiftledarens lista.
    [Fact]
    public async Task Remove_MessageDisappearsFromTheShiftLeadersList()
    {
        var sent = await _service.SendAsync(Anton, OngoingDepartureId, ValidRequest, Now);

        await _service.RemoveAsync(Anton, sent.Id);

        Assert.Empty(await _service.GetActiveAsync(Anton, OngoingDepartureId, Now.AddMinutes(1)));
    }

    // En annan skiftledare på samma fartyg får ta bort det Anton skickade, t.ex. nästa skift.
    [Fact]
    public async Task Remove_AnotherShiftLeaderOnTheSameShip_IsAllowed()
    {
        var sent = await _service.SendAsync(Anton, OngoingDepartureId, ValidRequest, Now);

        await _service.RemoveAsync(Maja, sent.Id);

        Assert.True(_messages.Saved.Single().Removed);
    }

    // Att ta bort samma meddelande en gång till är inget fel.
    [Fact]
    public async Task Remove_AlreadyRemoved_SucceedsAgain()
    {
        var sent = await _service.SendAsync(Anton, OngoingDepartureId, ValidRequest, Now);
        await _service.RemoveAsync(Anton, sent.Id);

        await _service.RemoveAsync(Maja, sent.Id);

        Assert.True(_messages.Saved.Single().Removed);
    }

    // Personal, ruttansvarig och admin får inte ta bort (KF-1). Meddelandet ligger kvar.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.RouteManager)]
    [InlineData(UserRole.Admin)]
    public async Task Remove_AnyRoleButShiftLeader_ThrowsForbiddenAndMessageStays(UserRole role)
    {
        var sent = await _service.SendAsync(Anton, OngoingDepartureId, ValidRequest, Now);
        var user = new CurrentUser(20, role, WorkplaceId: role == UserRole.Staff ? ShipId : null);

        var exception = await Assert.ThrowsAsync<ForbiddenException>(() => _service.RemoveAsync(user, sent.Id));

        Assert.Equal(PassengerMessageService.OnlyShiftLeadersManage, exception.Message);
        Assert.False(_messages.Saved.Single().Removed);
        Assert.Equal(0, _messages.SaveCount);
    }

    // Ett annat fartygs skiftledare får inte ta bort, och får samma nej som för ett meddelande som inte finns.
    [Fact]
    public async Task Remove_AnotherShipsMessageOrOneThatDoesNotExist_ThrowsTheSameForbidden()
    {
        var sent = await _service.SendAsync(Anton, OngoingDepartureId, ValidRequest, Now);

        var anotherShips = await Assert.ThrowsAsync<ForbiddenException>(() => _service.RemoveAsync(OtherShipsLeader, sent.Id));
        var missing = await Assert.ThrowsAsync<ForbiddenException>(() => _service.RemoveAsync(OtherShipsLeader, 9999));

        Assert.Equal(PassengerMessageService.NotYourMessage, anotherShips.Message);
        Assert.Equal(anotherShips.Message, missing.Message);
        Assert.False(_messages.Saved.Single().Removed);
        Assert.Equal(0, _messages.SaveCount);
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

        public List<string> CodeRequests { get; } = [];

        // Rutten heter alltid "Testrutt" här. Koden jämförs exakt, som i databasen.
        public Task<PublicDeparture?> GetPublicDepartureAsync(string publicCode)
        {
            CodeRequests.Add(publicCode);
            var match = _departures.Values.SingleOrDefault(departure => departure.PublicCode == publicCode);
            return Task.FromResult(match is null ? null : new PublicDeparture(match.Id, "Testrutt", match.DepartsAt));
        }

        public Task<IReadOnlyList<PassengerMessage>> GetByDepartureAsync(int departureId)
        {
            IReadOnlyList<PassengerMessage> result = Saved.Where(message => message.DepartureId == departureId).ToList();
            return Task.FromResult(result);
        }

        public int SaveCount { get; private set; }

        public Task<PassengerMessage?> GetByIdAsync(int messageId)
        {
            return Task.FromResult(Saved.SingleOrDefault(message => message.Id == messageId));
        }

        public Task SaveChangesAsync()
        {
            SaveCount++;
            return Task.CompletedTask;
        }

        // Databasen ger varje nytt meddelande ett id. Här görs det med en räknare och reflektion.
        public Task AddAsync(PassengerMessage message)
        {
            typeof(PassengerMessage).GetProperty(nameof(PassengerMessage.Id))!.SetValue(message, Saved.Count + 1);
            Saved.Add(message);
            return Task.CompletedTask;
        }
    }
}
