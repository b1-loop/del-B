using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Handovers;
using Serviceloggen.Application.Issues;
using Serviceloggen.Application.Shifts;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.UnitTests.Application.Handovers;

// Enhetstester för HandoverService. De kör utan databas, med låtsasrepositories ("fakes") längst ner i filen.
// Uppställningen: Anton (id 8) är skiftledare på fartyget och har dagskiftet. Maja (id 9) har nattskiftet,
// som börjar när dagskiftet slutar. På fartyget finns tre öppna problem, och i terminalen ett.
public class HandoverServiceTests
{
    private const int ShipId = 1;
    private const int TerminalId = 2;
    private const int AntonId = 8;
    private const int MajaId = 9;
    private const int DayShiftId = 40;
    private const int NightShiftId = 41;

    // Dagskiftet, och en tidpunkt mitt i det.
    private static readonly DateTime DayStart = new(2026, 12, 10, 5, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime DayEnd = new(2026, 12, 10, 17, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Noon = new(2026, 12, 10, 11, 0, 0, DateTimeKind.Utc);

    private static readonly CurrentUser Anton = new(AntonId, UserRole.ShiftLeader, WorkplaceId: ShipId);
    private static readonly CurrentUser Maja = new(MajaId, UserRole.ShiftLeader, WorkplaceId: ShipId);

    private static readonly HandOverRequest ValidRequest = new("Tekniker kommer 06:00.");

    private readonly FakeShiftRepository _shifts = new();
    private readonly FakeHandoverRepository _handovers = new();
    private readonly FakeIssueRepository _issues = new();
    private readonly HandoverService _service;

    public HandoverServiceTests()
    {
        _service = new HandoverService(_shifts, _handovers, _issues);

        _shifts.AddOngoing(AntonId, new OngoingShift(DayShiftId, ShipId, DayStart, DayEnd, IsHandedOver: false));
        _shifts.AddShift(DayShiftId, new Shift(ShipId, AntonId, DayStart, DayEnd));
        _shifts.AddShift(NightShiftId, new Shift(ShipId, MajaId, DayEnd, DayEnd.AddHours(12)));

        _issues.AddOpen(ShipId, 100, 101, 102);
        _issues.AddOpen(TerminalId, 200);
    }

    // ---- Mitt pågående skift (UC-3, förvillkoret) ----

    // Skiftledaren får sitt eget pågående skift.
    [Fact]
    public async Task GetMyShift_ShiftLeaderDuringOwnShift_ReturnsTheShift()
    {
        var shift = await _service.GetMyShiftAsync(Anton, Noon);

        Assert.NotNull(shift);
        Assert.Equal(DayShiftId, shift.Id);
        Assert.Equal(ShipId, shift.WorkplaceId);
        Assert.False(shift.IsHandedOver);
    }

    // Frågan ställs för den som står i token och med tiden som skickades in.
    [Fact]
    public async Task GetMyShift_AsksForTheUserInTheTokenAtTheGivenTime()
    {
        await _service.GetMyShiftAsync(Anton, Noon);

        Assert.Equal((AntonId, Noon), Assert.Single(_shifts.OngoingRequests));
    }

    // En skiftledare som inte har något skift just nu får null, inte ett fel och inte någon annans skift.
    // Maja arbetar på samma fartyg, men det är Anton som har dagskiftet.
    [Fact]
    public async Task GetMyShift_ShiftLeaderWithoutOngoingShift_ReturnsNull()
    {
        var shift = await _service.GetMyShiftAsync(Maja, Noon);

        Assert.Null(shift);
    }

    // Behörighetsmatrisen: personal, ruttansvarig och admin har inga skift att lämna över.
    // De nekas innan någon fråga ställs till databasen.
    [Theory]
    [InlineData(UserRole.Staff, ShipId)]
    [InlineData(UserRole.RouteManager, null)]
    [InlineData(UserRole.Admin, null)]
    public async Task GetMyShift_AnyOtherRole_ThrowsForbiddenWithoutAsking(UserRole role, int? workplaceId)
    {
        // Användaren har samma id som Anton. Det är rollen som avgör, inte id:t.
        var user = new CurrentUser(AntonId, role, workplaceId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetMyShiftAsync(user, Noon));

        Assert.Empty(_shifts.OngoingRequests);
    }

    // ---- Lämna över skiftet (US-2.1) ----

    // US-2.1, första och andra kriteriet: alla öppna problem på arbetsplatsen följer med, och överlämningen
    // sparas med tiden och vem som lämnade över. Mottagaren är nästa skift på arbetsplatsen.
    [Fact]
    public async Task HandOver_OwnOngoingShift_SavesHandoverWithAllOpenIssuesCommentUserAndTime()
    {
        await _service.HandOverAsync(Anton, DayShiftId, new HandOverRequest("  Tekniker kommer 06:00.  "), Noon);

        var saved = Assert.Single(_handovers.Added);
        Assert.Equal(DayShiftId, saved.FromShiftId);
        Assert.Equal(NightShiftId, saved.ToShiftId);
        Assert.Equal(AntonId, saved.HandedOverById);
        Assert.Equal(Noon, saved.HandedOverAt);
        Assert.Equal("Tekniker kommer 06:00.", saved.Comment);

        // Alla tre problemen på fartyget är med, och inget från terminalen.
        Assert.Equal(new[] { 100, 101, 102 }, saved.Issues.Select(issue => issue.IssueId).OrderBy(id => id));

        // Överlämningen är okvitterad från början (US-2.2).
        Assert.False(saved.IsAcknowledged);
    }

    // Metoden svarar med id:t som överlämningen fick när den sparades.
    [Fact]
    public async Task HandOver_OwnOngoingShift_ReturnsTheNewHandoversId()
    {
        var handoverId = await _service.HandOverAsync(Anton, DayShiftId, ValidRequest, Noon);

        Assert.Equal(_handovers.Added.Single().Id, handoverId);
    }

    // KF-7: listan med problem hämtas för skiftets arbetsplats. Anropet har inget fält där ett problem kan väljas bort.
    [Fact]
    public async Task HandOver_AsksForOpenIssuesOnTheShiftsWorkplace()
    {
        await _service.HandOverAsync(Anton, DayShiftId, ValidRequest, Noon);

        Assert.Equal(ShipId, Assert.Single(_issues.OpenRequests));
    }

    // US-2.1, tredje kriteriet: utan öppna problem går det att lämna över med bara en kommentar.
    [Fact]
    public async Task HandOver_NoOpenIssues_SavesHandoverWithOnlyTheComment()
    {
        _issues.Clear(ShipId);

        await _service.HandOverAsync(Anton, DayShiftId, ValidRequest, Noon);

        var saved = Assert.Single(_handovers.Added);
        Assert.Empty(saved.Issues);
        Assert.Equal("Tekniker kommer 06:00.", saved.Comment);
    }

    // UC-3, felflöde 5a: inget nästa skift är inlagt. Överlämningen sparas ändå, utan mottagande skift.
    [Fact]
    public async Task HandOver_NoNextShift_SavesHandoverWithoutReceivingShift()
    {
        _shifts.RemoveShift(NightShiftId);

        await _service.HandOverAsync(Anton, DayShiftId, ValidRequest, Noon);

        Assert.Null(Assert.Single(_handovers.Added).ToShiftId);
    }

    // Nästa skift söks på samma arbetsplats, från tiden då det egna skiftet slutar.
    [Fact]
    public async Task HandOver_LooksForTheNextShiftOnTheSameWorkplaceFromTheEndOfTheShift()
    {
        await _service.HandOverAsync(Anton, DayShiftId, ValidRequest, Noon);

        Assert.Equal((ShipId, DayEnd), Assert.Single(_shifts.NextShiftRequests));
    }

    // UC-3, felflöde 4a: Maja är skiftledare på samma fartyg men försöker lämna över Antons skift. Det nekas.
    [Fact]
    public async Task HandOver_AnotherShiftLeadersShift_ThrowsForbiddenAndSavesNothing()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.HandOverAsync(Maja, DayShiftId, ValidRequest, Noon));

        Assert.Empty(_handovers.Added);
    }

    // Ett skift som inte finns ger samma nej, med samma text, som någon annans skift.
    [Fact]
    public async Task HandOver_ShiftDoesNotExist_ThrowsSameForbiddenAsForAnotherLeadersShift()
    {
        var missing = await Assert.ThrowsAsync<ForbiddenException>(() => _service.HandOverAsync(Maja, 999, ValidRequest, Noon));
        var notMine = await Assert.ThrowsAsync<ForbiddenException>(() => _service.HandOverAsync(Maja, DayShiftId, ValidRequest, Noon));

        Assert.Equal(notMine.Message, missing.Message);
        Assert.Empty(_handovers.Added);
    }

    // Behörighetsmatrisen: personal, ruttansvarig och admin lämnar inte över. De nekas innan skiftet ens slås upp.
    [Theory]
    [InlineData(UserRole.Staff, ShipId)]
    [InlineData(UserRole.RouteManager, null)]
    [InlineData(UserRole.Admin, null)]
    public async Task HandOver_AnyOtherRole_ThrowsForbiddenWithoutLookingUpTheShift(UserRole role, int? workplaceId)
    {
        // Användaren har samma id som skiftets skiftledare. Det är rollen som avgör.
        var user = new CurrentUser(AntonId, role, workplaceId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.HandOverAsync(user, DayShiftId, ValidRequest, Noon));

        Assert.Empty(_shifts.ShiftRequests);
        Assert.Empty(_handovers.Added);
    }

    // Beslut 45: bara ett pågående skift kan lämnas över. Före starten och från och med slutet nekas det.
    // Sista sekunden av skiftet går bra.
    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(43199, true)]
    [InlineData(43200, false)]
    public async Task HandOver_OnlyWhileTheShiftIsOngoing(int secondsAfterStart, bool expectedAllowed)
    {
        var at = DayStart.AddSeconds(secondsAfterStart);

        if (expectedAllowed)
        {
            await _service.HandOverAsync(Anton, DayShiftId, ValidRequest, at);
            Assert.Single(_handovers.Added);
        }
        else
        {
            await Assert.ThrowsAsync<DomainException>(() => _service.HandOverAsync(Anton, DayShiftId, ValidRequest, at));
            Assert.Empty(_handovers.Added);
        }
    }

    // Ett skift lämnas över en gång. Ett andra försök nekas, och den första överlämningen står kvar ensam.
    [Fact]
    public async Task HandOver_ShiftAlreadyHandedOver_ThrowsDomainExceptionAndKeepsTheFirst()
    {
        await _service.HandOverAsync(Anton, DayShiftId, ValidRequest, Noon);

        var exception = await Assert.ThrowsAsync<DomainException>(
            () => _service.HandOverAsync(Anton, DayShiftId, new HandOverRequest("Ändrar mig."), Noon.AddMinutes(5)));

        Assert.Equal("Skiftet är redan överlämnat.", exception.Message);
        Assert.Equal("Tekniker kommer 06:00.", Assert.Single(_handovers.Added).Comment);
    }

    // Kommentaren krävs alltid, även när det finns öppna problem att lämna över.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task HandOver_EmptyComment_ThrowsDomainExceptionAndSavesNothing(string? comment)
    {
        var exception = await Assert.ThrowsAsync<DomainException>(
            () => _service.HandOverAsync(Anton, DayShiftId, new HandOverRequest(comment), Noon));

        Assert.Equal("Skriv en kommentar till nästa skift.", exception.Message);
        Assert.Empty(_handovers.Added);
    }

    // Behörigheten avgörs före allt annat: Maja får 403 för Antons skift även med tom kommentar (beslut 38).
    [Fact]
    public async Task HandOver_AnotherLeadersShiftWithEmptyComment_ThrowsForbiddenNotDomainException()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.HandOverAsync(Maja, DayShiftId, new HandOverRequest(""), Noon));
    }

    // ---- Överlämningar som väntar på mig (US-2.2) ----

    // Skiftledaren får de överlämningar som repositoryt har för hen.
    [Fact]
    public async Task GetPending_ShiftLeader_ReturnsTheHandoversWaitingForThem()
    {
        var waiting = new HandoverDetails(7, "Anton", Noon, "Tekniker kommer 06:00.", null, null,
            new[] { new HandoverIssueItem(100, "Hytt 7312", "Hytt", IsRecurring: true, IssueSeverity.High, IssueStatus.Open) });
        _handovers.AddPending(MajaId, waiting);

        var pending = await _service.GetPendingAsync(Maja, Noon);

        Assert.Equal(waiting, Assert.Single(pending));
    }

    // Frågan ställs för den som står i token, med hens arbetsplats. Anton får inte det som väntar på Maja.
    [Fact]
    public async Task GetPending_AsksForTheUserAndWorkplaceInTheToken()
    {
        _handovers.AddPending(MajaId, new HandoverDetails(7, "Anton", Noon, "Till Maja.", null, null, []));

        var pending = await _service.GetPendingAsync(Anton, Noon);

        Assert.Empty(pending);
        Assert.Equal((AntonId, (int?)ShipId), Assert.Single(_handovers.PendingRequests));
    }

    // US-2.3: en överlämning som har väntat i mer än 30 minuter märks som försenad. En nyare gör det inte.
    [Fact]
    public async Task GetPending_MarksHandoversOlderThanThirtyMinutesAsOverdue()
    {
        _handovers.AddPending(MajaId, new HandoverDetails(7, "Anton", Noon.AddMinutes(-31), "Gammal.", null, null, []));
        _handovers.AddPending(MajaId, new HandoverDetails(8, "Anton", Noon.AddMinutes(-10), "Ny.", null, null, []));

        var pending = await _service.GetPendingAsync(Maja, Noon);

        Assert.True(pending.Single(handover => handover.Id == 7).IsOverdue);
        Assert.False(pending.Single(handover => handover.Id == 8).IsOverdue);
    }

    // Den som lämnade över ser samma sak på sina egna: försenad om mottagaren inte har kvitterat efter 30 minuter,
    // men aldrig försenad när den väl är kvitterad.
    [Fact]
    public async Task GetSent_MarksOnlyUnacknowledgedOldHandoversAsOverdue()
    {
        _handovers.AddSent(AntonId, new HandoverDetails(7, "Anton", Noon.AddHours(-2), "Okvitterad.", null, null, []));
        _handovers.AddSent(AntonId, new HandoverDetails(8, "Anton", Noon.AddHours(-3), "Kvitterad sent.", "Maja", Noon.AddHours(-1), []));

        var sent = await _service.GetSentAsync(Anton, Noon);

        Assert.True(sent.Single(handover => handover.Id == 7).IsOverdue);
        Assert.False(sent.Single(handover => handover.Id == 8).IsOverdue);
    }

    // Inget väntar: svaret är en tom lista, inte ett fel.
    [Fact]
    public async Task GetPending_NothingWaiting_ReturnsEmptyList()
    {
        Assert.Empty(await _service.GetPendingAsync(Maja, Noon));
    }

    // Behörighetsmatrisen: bara skiftledare kvitterar. Personal, ruttansvarig och admin nekas
    // innan någon fråga ställs till databasen.
    [Theory]
    [InlineData(UserRole.Staff, ShipId)]
    [InlineData(UserRole.RouteManager, null)]
    [InlineData(UserRole.Admin, null)]
    public async Task GetPending_AnyOtherRole_ThrowsForbiddenWithoutAsking(UserRole role, int? workplaceId)
    {
        // Användaren har samma id som Maja, som har en överlämning som väntar. Det är rollen som avgör.
        _handovers.AddPending(MajaId, new HandoverDetails(7, "Anton", Noon, "Till Maja.", null, null, []));
        var user = new CurrentUser(MajaId, role, workplaceId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetPendingAsync(user, Noon));

        Assert.Empty(_handovers.PendingRequests);
    }

    // ---- Mina egna överlämningar (US-2.2, andra kriteriet) ----

    // Den som lämnade över ser sin överlämning, med namnet på den som kvitterade och tiden.
    [Fact]
    public async Task GetSent_ShiftLeader_ReturnsTheirOwnHandoversWithTheAcknowledgement()
    {
        var acknowledged = new HandoverDetails(7, "Anton", Noon, "Tekniker kommer 06:00.", "Maja", Noon.AddMinutes(10), []);
        _handovers.AddSent(AntonId, acknowledged);

        var sent = await _service.GetSentAsync(Anton, Noon);

        var handover = Assert.Single(sent);
        Assert.Equal("Maja", handover.AcknowledgedByName);
        Assert.Equal(Noon.AddMinutes(10), handover.AcknowledgedAt);
    }

    // Frågan ställs för den som står i token, och ber om högst fem. Maja får inte Antons överlämningar.
    [Fact]
    public async Task GetSent_AsksForTheUserInTheTokenAndAtMostFive()
    {
        _handovers.AddSent(AntonId, new HandoverDetails(7, "Anton", Noon, "Från Anton.", null, null, []));

        var sent = await _service.GetSentAsync(Maja, Noon);

        Assert.Empty(sent);
        Assert.Equal((MajaId, 5), Assert.Single(_handovers.SentRequests));
    }

    // Behörighetsmatrisen: personal, ruttansvarig och admin lämnar inte över och har inget att se här.
    [Theory]
    [InlineData(UserRole.Staff, ShipId)]
    [InlineData(UserRole.RouteManager, null)]
    [InlineData(UserRole.Admin, null)]
    public async Task GetSent_AnyOtherRole_ThrowsForbiddenWithoutAsking(UserRole role, int? workplaceId)
    {
        // Användaren har samma id som Anton, som har lämnat över. Det är rollen som avgör.
        _handovers.AddSent(AntonId, new HandoverDetails(7, "Anton", Noon, "Från Anton.", null, null, []));
        var user = new CurrentUser(AntonId, role, workplaceId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetSentAsync(user, Noon));

        Assert.Empty(_handovers.SentRequests);
    }

    // ---- Kvittera en överlämning (US-2.2) ----

    private const int HandoverId = 70;

    // En överlämning från Anton, gjord vid lunchtid, som testerna riktar till den som ska kunna kvittera.
    private static Handover HandoverFromAnton() => new(DayShiftId, NightShiftId, AntonId, "Tekniker kommer 06:00.", Noon, []);

    // US-2.2, första kriteriet: mottagaren kvitterar, och det sparas vem som kvitterade och när.
    [Fact]
    public async Task Acknowledge_HandoverAddressedToTheUser_SavesWhoAcknowledgedAndWhen()
    {
        var handover = HandoverFromAnton();
        _handovers.AddAddressed(HandoverId, MajaId, handover);
        var at = Noon.AddMinutes(10);

        await _service.AcknowledgeAsync(Maja, HandoverId, at);

        Assert.True(handover.IsAcknowledged);
        Assert.Equal(MajaId, handover.AcknowledgedById);
        Assert.Equal(at, handover.AcknowledgedAt);
        Assert.Equal(1, _handovers.SaveCount);
    }

    // Frågan ställs för överlämningen i anropet, och för användaren och arbetsplatsen i token.
    [Fact]
    public async Task Acknowledge_AsksForTheHandoverWithTheUserAndWorkplaceInTheToken()
    {
        _handovers.AddAddressed(HandoverId, MajaId, HandoverFromAnton());

        await _service.AcknowledgeAsync(Maja, HandoverId, Noon.AddMinutes(10));

        Assert.Equal((HandoverId, MajaId, (int?)ShipId), Assert.Single(_handovers.AddressedRequests));
    }

    // En överlämning som är riktad till någon annan kan inte kvitteras. Ingenting sparas.
    [Fact]
    public async Task Acknowledge_HandoverAddressedToSomeoneElse_ThrowsForbiddenAndSavesNothing()
    {
        var handover = HandoverFromAnton();
        _handovers.AddAddressed(HandoverId, MajaId, handover);
        var stranger = new CurrentUser(99, UserRole.ShiftLeader, WorkplaceId: TerminalId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.AcknowledgeAsync(stranger, HandoverId, Noon.AddMinutes(10)));

        Assert.False(handover.IsAcknowledged);
        Assert.Equal(0, _handovers.SaveCount);
    }

    // En överlämning som inte finns ger samma nej, med samma text, som en som är till någon annan.
    [Fact]
    public async Task Acknowledge_HandoverDoesNotExist_ThrowsSameForbiddenAsForSomeoneElses()
    {
        _handovers.AddAddressed(HandoverId, MajaId, HandoverFromAnton());
        var stranger = new CurrentUser(99, UserRole.ShiftLeader, WorkplaceId: TerminalId);

        var missing = await Assert.ThrowsAsync<ForbiddenException>(() => _service.AcknowledgeAsync(Maja, 999, Noon.AddMinutes(10)));
        var notMine = await Assert.ThrowsAsync<ForbiddenException>(() => _service.AcknowledgeAsync(stranger, HandoverId, Noon.AddMinutes(10)));

        Assert.Equal(notMine.Message, missing.Message);
    }

    // Den första kvitteringen gäller. Ett andra försök nekas, och namnet och tiden från första gången står kvar.
    [Fact]
    public async Task Acknowledge_AlreadyAcknowledged_ThrowsDomainExceptionAndKeepsTheFirst()
    {
        var handover = HandoverFromAnton();
        _handovers.AddAddressed(HandoverId, MajaId, handover);
        var first = Noon.AddMinutes(10);
        await _service.AcknowledgeAsync(Maja, HandoverId, first);

        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.AcknowledgeAsync(Maja, HandoverId, Noon.AddMinutes(40)));

        Assert.Equal("Överlämningen är redan kvitterad.", exception.Message);
        Assert.Equal(first, handover.AcknowledgedAt);
        Assert.Equal(1, _handovers.SaveCount);
    }

    // Behörighetsmatrisen: bara skiftledare kvitterar. Personal, ruttansvarig och admin nekas
    // innan överlämningen ens slås upp.
    [Theory]
    [InlineData(UserRole.Staff, ShipId)]
    [InlineData(UserRole.RouteManager, null)]
    [InlineData(UserRole.Admin, null)]
    public async Task Acknowledge_AnyOtherRole_ThrowsForbiddenWithoutLookingUpTheHandover(UserRole role, int? workplaceId)
    {
        // Användaren har samma id som Maja, som överlämningen är riktad till. Det är rollen som avgör.
        var handover = HandoverFromAnton();
        _handovers.AddAddressed(HandoverId, MajaId, handover);
        var user = new CurrentUser(MajaId, role, workplaceId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.AcknowledgeAsync(user, HandoverId, Noon.AddMinutes(10)));

        Assert.Empty(_handovers.AddressedRequests);
        Assert.False(handover.IsAcknowledged);
    }

    // Ett skyddsnät: skulle repositoryt av misstag lämna ut avsändarens egen överlämning stoppar entiteten
    // kvitteringen ändå. Ingen kvitterar sin egen överlämning, och ingenting sparas.
    [Fact]
    public async Task Acknowledge_RepositoryReturnsTheSendersOwnHandover_DomainStillRefuses()
    {
        var handover = HandoverFromAnton();
        _handovers.AddAddressed(HandoverId, AntonId, handover);

        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.AcknowledgeAsync(Anton, HandoverId, Noon.AddMinutes(10)));

        Assert.Equal("Du kan inte kvittera din egen överlämning.", exception.Message);
        Assert.False(handover.IsAcknowledged);
        Assert.Equal(0, _handovers.SaveCount);
    }

    // Låtsasversion av IShiftRepository.
    private class FakeShiftRepository : IShiftRepository
    {
        private readonly Dictionary<int, OngoingShift> _ongoing = new();
        private readonly Dictionary<int, Shift> _shifts = new();

        // Varje fråga skrivs upp, så att ett test kan visa vad som frågades efter, eller att ingen fråga ställdes.
        public List<(int ShiftLeaderId, DateTime UtcNow)> OngoingRequests { get; } = new();
        public List<int> ShiftRequests { get; } = new();
        public List<(int WorkplaceId, DateTime FromUtc)> NextShiftRequests { get; } = new();

        public void AddOngoing(int shiftLeaderId, OngoingShift shift) => _ongoing[shiftLeaderId] = shift;

        // Entiteten Shift får sitt id av databasen, så här hålls id:t vid sidan av, som nyckel.
        public void AddShift(int shiftId, Shift shift) => _shifts[shiftId] = shift;

        public void RemoveShift(int shiftId) => _shifts.Remove(shiftId);

        // Svarar med skiftet bara om tidpunkten ligger inom det, som det riktiga repositoryt.
        public Task<OngoingShift?> GetOngoingForLeaderAsync(int shiftLeaderId, DateTime utcNow)
        {
            OngoingRequests.Add((shiftLeaderId, utcNow));

            var shift = _ongoing.GetValueOrDefault(shiftLeaderId);
            var isOngoing = shift is not null && shift.StartsAt <= utcNow && utcNow < shift.EndsAt;

            return Task.FromResult(isOngoing ? shift : null);
        }

        public Task<Shift?> GetByIdAsync(int shiftId)
        {
            ShiftRequests.Add(shiftId);
            return Task.FromResult(_shifts.GetValueOrDefault(shiftId));
        }

        // Skiftet som pågick på arbetsplatsen vid tidpunkten. Överlämningen använder inte frågan,
        // men kontraktet kräver att metoden finns.
        public Task<Shift?> GetAtAsync(int workplaceId, DateTime atUtc)
        {
            return Task.FromResult(_shifts.Values.FirstOrDefault(shift => shift.WorkplaceId == workplaceId && shift.IsOngoingAt(atUtc)));
        }

        // Det skift på arbetsplatsen som börjar tidigast vid eller efter tidpunkten, som det riktiga repositoryt.
        public Task<int?> GetNextShiftIdAsync(int workplaceId, DateTime fromUtc)
        {
            NextShiftRequests.Add((workplaceId, fromUtc));

            var next = _shifts
                .Where(pair => pair.Value.WorkplaceId == workplaceId && pair.Value.StartsAt >= fromUtc)
                .OrderBy(pair => pair.Value.StartsAt)
                .Select(pair => (int?)pair.Key)
                .FirstOrDefault();

            return Task.FromResult(next);
        }
    }

    // Låtsasversion av IHandoverRepository. Den håller de sparade överlämningarna i en lista.
    private class FakeHandoverRepository : IHandoverRepository
    {
        public List<Handover> Added { get; } = new();

        public Task<bool> ExistsForShiftAsync(int shiftId)
        {
            return Task.FromResult(Added.Any(handover => handover.FromShiftId == shiftId));
        }

        public Task AddAsync(Handover handover)
        {
            Added.Add(handover);
            return Task.CompletedTask;
        }

        // Överlämningar som väntar, per användare. Vilka som väntar på vem bestäms här av testet.
        // Den riktiga regeln ligger i frågan mot databasen och bevisas av integrationstesterna.
        private readonly Dictionary<int, List<HandoverDetails>> _pending = new();

        // Varje fråga skrivs upp, så att ett test kan visa vad som frågades efter, eller att ingen fråga ställdes.
        public List<(int UserId, int? WorkplaceId)> PendingRequests { get; } = new();

        public void AddPending(int userId, HandoverDetails handover)
        {
            if (!_pending.ContainsKey(userId)) _pending[userId] = new List<HandoverDetails>();
            _pending[userId].Add(handover);
        }

        // Överlämningar som en användare själv har gjort.
        private readonly Dictionary<int, List<HandoverDetails>> _sent = new();

        public List<(int UserId, int Limit)> SentRequests { get; } = new();

        public void AddSent(int userId, HandoverDetails handover)
        {
            if (!_sent.ContainsKey(userId)) _sent[userId] = new List<HandoverDetails>();
            _sent[userId].Add(handover);
        }

        public Task<IReadOnlyList<HandoverDetails>> GetSentByAsync(int userId, int limit)
        {
            SentRequests.Add((userId, limit));
            IReadOnlyList<HandoverDetails> result = (_sent.GetValueOrDefault(userId) ?? new List<HandoverDetails>()).Take(limit).ToList();
            return Task.FromResult(result);
        }

        // Överlämningar som är riktade till en viss användare, med id:t vid sidan av som nyckel.
        // Vem som är mottagare bestäms här av testet. Den riktiga regeln ligger i frågan mot databasen.
        private readonly Dictionary<(int HandoverId, int UserId), Handover> _addressed = new();

        public List<(int HandoverId, int UserId, int? WorkplaceId)> AddressedRequests { get; } = new();

        // Hur många gånger ändringar har sparats.
        public int SaveCount { get; private set; }

        public void AddAddressed(int handoverId, int userId, Handover handover) => _addressed[(handoverId, userId)] = handover;

        public Task<Handover?> GetAddressedToAsync(int handoverId, int userId, int? workplaceId)
        {
            AddressedRequests.Add((handoverId, userId, workplaceId));
            return Task.FromResult(_addressed.GetValueOrDefault((handoverId, userId)));
        }

        public Task SaveChangesAsync()
        {
            SaveCount++;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<HandoverDetails>> GetPendingForAsync(int userId, int? workplaceId)
        {
            PendingRequests.Add((userId, workplaceId));
            IReadOnlyList<HandoverDetails> result = _pending.GetValueOrDefault(userId) ?? new List<HandoverDetails>();
            return Task.FromResult(result);
        }
    }

    // Låtsasversion av IIssueRepository. HandoverService använder bara listan över öppna problem,
    // så de andra metoderna kastar ett fel om något test skulle råka anropa dem.
    private class FakeIssueRepository : IIssueRepository
    {
        private readonly Dictionary<int, List<OpenIssueItem>> _open = new();

        // Arbetsplatserna som listan har hämtats för.
        public List<int> OpenRequests { get; } = new();

        public void AddOpen(int workplaceId, params int[] issueIds)
        {
            _open[workplaceId] = issueIds
                .Select(id => new OpenIssueItem(id, $"Plats {id}", "Hytt", "Ida", DayStart, IsRecurring: false, IssueSeverity.Medium))
                .ToList();
        }

        public void Clear(int workplaceId) => _open.Remove(workplaceId);

        public Task<IReadOnlyList<OpenIssueItem>> GetOpenByWorkplaceAsync(int workplaceId)
        {
            OpenRequests.Add(workplaceId);
            IReadOnlyList<OpenIssueItem> result = _open.GetValueOrDefault(workplaceId) ?? new List<OpenIssueItem>();
            return Task.FromResult(result);
        }

        public Task<IssueDetails?> GetDetailsAsync(int issueId) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> GetLocationsLoggedSinceAsync(int workplaceId, int categoryId, DateTime sinceUtc) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> GetLocationsLoggedBetweenAsync(int workplaceId, int categoryId, DateTime fromUtc, DateTime toUtc) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> GetOtherLocationsLoggedBetweenAsync(int workplaceId, int categoryId, DateTime fromUtc, DateTime toUtc, int exceptIssueId) => throw new NotSupportedException();
        public Task<IReadOnlyList<OpenIssueItem>> GetOpenInCategoryAsync(int workplaceId, int categoryId) => throw new NotSupportedException();
        public Task<IReadOnlyList<ClosedIssueItem>> SearchClosedAsync(int workplaceId, IReadOnlyList<string> words, DateTime? closedFromUtc, int limit) => throw new NotSupportedException();
        public Task AddAsync(Issue issue) => throw new NotSupportedException();
        public Task<Issue?> GetByIdAsync(int issueId) => throw new NotSupportedException();
        public Task SaveChangesAsync() => throw new NotSupportedException();
    }
}
