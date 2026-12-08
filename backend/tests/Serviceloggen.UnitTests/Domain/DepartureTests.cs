using Serviceloggen.Domain.Entities;

namespace Serviceloggen.UnitTests.Domain;

// Enhetstester för entiteten Departure.
// De bevisar reglerna för tiderna och när en avgång räknas som pågående,
// vilket US-1.1 bygger på: ett problem ombord sparar den pågående avgången.
public class DepartureTests
{
    // En påhittad avgång som testerna utgår från: 18:45 till 09:15 nästa morgon, i UTC.
    private static readonly DateTime DepartsAt = new(2026, 12, 8, 18, 45, 0, DateTimeKind.Utc);
    private static readonly DateTime ArrivesAt = new(2026, 12, 9, 9, 15, 0, DateTimeKind.Utc);

    // Ankomsten måste ligga efter avgången. Lika tider eller en tidigare ankomst ska nekas.
    [Theory]
    [InlineData(0)]
    [InlineData(-60)]
    public void Constructor_ArrivalNotAfterDeparture_Throws(int minutesAfterDeparture)
    {
        // Givet: en ankomsttid som är lika med eller före avgångstiden.
        var arrivesAt = DepartsAt.AddMinutes(minutesAfterDeparture);

        // När och Så: att skapa avgången ska kasta ett fel.
        Assert.Throws<ArgumentException>(() => new Departure(routeId: 1, shipId: 1, DepartsAt, arrivesAt));
    }

    // Tider som inte är i UTC ska nekas, så att lokal tid aldrig sparas av misstag.
    [Fact]
    public void Constructor_LocalTime_Throws()
    {
        // Givet: en avgångstid som är märkt som lokal tid.
        var localDepartsAt = new DateTime(2026, 12, 8, 18, 45, 0, DateTimeKind.Local);

        // När och Så: att skapa avgången ska kasta ett fel.
        Assert.Throws<ArgumentException>(() => new Departure(routeId: 1, shipId: 1, localDepartsAt, ArrivesAt));
    }

    // Avgången pågår från avgångstiden fram till ankomsttiden.
    // Varje rad anger hur många minuter efter avgången klockan är, och vad svaret ska bli.
    [Theory]
    [InlineData(-1, false)]   // en minut före avgång: pågår inte än
    [InlineData(0, true)]     // exakt vid avgång: pågår
    [InlineData(120, true)]   // två timmar ut på resan: pågår
    [InlineData(870, false)]  // exakt vid ankomst (14,5 timmar): pågår inte längre
    public void IsOngoingAt_ReturnsExpected(int minutesAfterDeparture, bool expected)
    {
        // Givet: avgången 18:45 till 09:15 och en tidpunkt i förhållande till avgången.
        var departure = new Departure(routeId: 1, shipId: 1, DepartsAt, ArrivesAt);
        var now = DepartsAt.AddMinutes(minutesAfterDeparture);

        // När: vi frågar om avgången pågår vid den tidpunkten.
        var isOngoing = departure.IsOngoingAt(now);

        // Så: svaret ska vara det förväntade.
        Assert.Equal(expected, isOngoing);
    }
}
