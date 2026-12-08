using Serviceloggen.Domain.Entities;

namespace Serviceloggen.UnitTests.Domain;

// Enhetstester för entiteten Shift.
// De bevisar reglerna för skiftets tider och när ett skift räknas som pågående,
// vilket US-2.1 bygger på: "Givet att jag har ett pågående skift".
public class ShiftTests
{
    // Ett påhittat skift som testerna utgår från: 14:00 till 22:00, i UTC.
    private static readonly DateTime StartsAt = new(2026, 12, 8, 14, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime EndsAt = new(2026, 12, 8, 22, 0, 0, DateTimeKind.Utc);

    // Slutet måste ligga efter starten. Lika tider eller ett tidigare slut ska nekas.
    [Theory]
    [InlineData(0)]
    [InlineData(-60)]
    public void Constructor_EndNotAfterStart_Throws(int minutesAfterStart)
    {
        // Givet: en sluttid som är lika med eller före starttiden.
        var endsAt = StartsAt.AddMinutes(minutesAfterStart);

        // När och Så: att skapa skiftet ska kasta ett fel.
        Assert.Throws<ArgumentException>(() => new Shift(workplaceId: 1, shiftLeaderId: 9, StartsAt, endsAt));
    }

    // Skiftet pågår från starten fram till slutet.
    // Varje rad anger hur många minuter efter starten klockan är, och vad svaret ska bli.
    [Theory]
    [InlineData(-1, false)]   // en minut före start: pågår inte än
    [InlineData(0, true)]     // exakt vid start: pågår
    [InlineData(240, true)]   // fyra timmar in: pågår
    [InlineData(480, false)]  // exakt vid slutet (åtta timmar): pågår inte längre
    public void IsOngoingAt_ReturnsExpected(int minutesAfterStart, bool expected)
    {
        // Givet: skiftet 14:00 till 22:00 och en tidpunkt i förhållande till starten.
        var shift = new Shift(workplaceId: 1, shiftLeaderId: 9, StartsAt, EndsAt);
        var now = StartsAt.AddMinutes(minutesAfterStart);

        // När och Så: svaret ska vara det förväntade.
        Assert.Equal(expected, shift.IsOngoingAt(now));
    }

    // Två skift som avlöser varandra ska aldrig pågå samtidigt.
    // Vid skiftbytet 22:00 gäller bara det nya skiftet.
    [Fact]
    public void IsOngoingAt_AtShiftChange_OnlyNextShiftIsOngoing()
    {
        // Givet: ett skift 14:00–22:00 och nästa skift 22:00–06:00.
        var currentShift = new Shift(workplaceId: 1, shiftLeaderId: 9, StartsAt, EndsAt);
        var nextShift = new Shift(workplaceId: 1, shiftLeaderId: 10, EndsAt, EndsAt.AddHours(8));

        // När och Så: exakt 22:00 pågår bara det nya skiftet.
        Assert.False(currentShift.IsOngoingAt(EndsAt));
        Assert.True(nextShift.IsOngoingAt(EndsAt));
    }
}
