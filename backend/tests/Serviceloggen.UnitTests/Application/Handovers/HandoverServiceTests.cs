using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Handovers;
using Serviceloggen.Application.Shifts;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.UnitTests.Application.Handovers;

// Enhetstester för HandoverService. De kör utan databas, med ett låtsasrepository (en "fake") längst ner i filen.
// Uppställningen: Anton (id 8) är skiftledare på fartyget och har skiftet 06–18. Maja (id 9) har skiftet 18–06.
public class HandoverServiceTests
{
    private const int ShipId = 1;
    private const int AntonId = 8;
    private const int MajaId = 9;
    private const int DayShiftId = 40;

    // Dagskiftet, och en tidpunkt mitt i det.
    private static readonly DateTime DayStart = new(2026, 12, 10, 5, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime DayEnd = new(2026, 12, 10, 17, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Noon = new(2026, 12, 10, 11, 0, 0, DateTimeKind.Utc);

    private static readonly CurrentUser Anton = new(AntonId, UserRole.ShiftLeader, WorkplaceId: ShipId);
    private static readonly CurrentUser Maja = new(MajaId, UserRole.ShiftLeader, WorkplaceId: ShipId);

    private readonly FakeShiftRepository _shifts = new();
    private readonly HandoverService _service;

    public HandoverServiceTests()
    {
        _service = new HandoverService(_shifts);
        _shifts.Add(AntonId, new OngoingShift(DayShiftId, ShipId, DayStart, DayEnd, IsHandedOver: false));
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

        Assert.Equal((AntonId, Noon), Assert.Single(_shifts.Requests));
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

        Assert.Empty(_shifts.Requests);
    }

    // Låtsasversion av IShiftRepository. Den håller högst ett pågående skift per skiftledare.
    private class FakeShiftRepository : IShiftRepository
    {
        private readonly Dictionary<int, OngoingShift> _ongoing = new();

        // Varje fråga skrivs upp, så att ett test kan visa vem som frågades efter, eller att ingen fråga ställdes.
        public List<(int ShiftLeaderId, DateTime UtcNow)> Requests { get; } = new();

        public void Add(int shiftLeaderId, OngoingShift shift)
        {
            _ongoing[shiftLeaderId] = shift;
        }

        // Svarar med skiftet bara om tidpunkten ligger inom det, som det riktiga repositoryt.
        public Task<OngoingShift?> GetOngoingForLeaderAsync(int shiftLeaderId, DateTime utcNow)
        {
            Requests.Add((shiftLeaderId, utcNow));

            var shift = _ongoing.GetValueOrDefault(shiftLeaderId);
            var isOngoing = shift is not null && shift.StartsAt <= utcNow && utcNow < shift.EndsAt;

            return Task.FromResult(isOngoing ? shift : null);
        }
    }
}
