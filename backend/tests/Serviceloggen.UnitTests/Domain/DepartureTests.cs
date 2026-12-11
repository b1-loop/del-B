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

    // En giltig publik kod för testerna: åtta tillåtna tecken.
    private const string Code = "abcd2345";

    // Ankomsten måste ligga efter avgången. Lika tider eller en tidigare ankomst ska nekas.
    [Theory]
    [InlineData(0)]
    [InlineData(-60)]
    public void Constructor_ArrivalNotAfterDeparture_Throws(int minutesAfterDeparture)
    {
        // Givet: en ankomsttid som är lika med eller före avgångstiden.
        var arrivesAt = DepartsAt.AddMinutes(minutesAfterDeparture);

        // När och Så: att skapa avgången ska kasta ett fel.
        Assert.Throws<ArgumentException>(() => new Departure(routeId: 1, shipId: 1, DepartsAt, arrivesAt, Code));
    }

    // Tider som inte är i UTC ska nekas, så att lokal tid aldrig sparas av misstag.
    [Fact]
    public void Constructor_LocalTime_Throws()
    {
        // Givet: en avgångstid som är märkt som lokal tid.
        var localDepartsAt = new DateTime(2026, 12, 8, 18, 45, 0, DateTimeKind.Local);

        // När och Så: att skapa avgången ska kasta ett fel.
        Assert.Throws<ArgumentException>(() => new Departure(routeId: 1, shipId: 1, localDepartsAt, ArrivesAt, Code));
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
        var departure = new Departure(routeId: 1, shipId: 1, DepartsAt, ArrivesAt, Code);
        var now = DepartsAt.AddMinutes(minutesAfterDeparture);

        // När: vi frågar om avgången pågår vid den tidpunkten.
        var isOngoing = departure.IsOngoingAt(now);

        // Så: svaret ska vara det förväntade.
        Assert.Equal(expected, isOngoing);
    }

    // ---- Överlapp mellan avgångar (#49) ----

    // Avgången i testet går 18:45 och är framme 14,5 timmar senare. Talen är minuter efter avgångstiden.
    // Två resor överlappar om de har någon tid gemensam. Att den ena börjar när den andra slutar räknas inte.
    [Theory]
    [InlineData(-120, -60, false)]  // slutar före
    [InlineData(-120, 0, false)]    // slutar exakt när resan börjar
    [InlineData(-120, 1, true)]     // går en minut in i resan
    [InlineData(60, 120, true)]     // helt inuti
    [InlineData(-60, 1000, true)]   // omsluter hela resan
    [InlineData(869, 900, true)]    // börjar en minut före ankomst
    [InlineData(870, 900, false)]   // börjar exakt vid ankomst
    public void Overlaps_ReturnsExpected(int fromMinutes, int toMinutes, bool expected)
    {
        var departure = new Departure(1, 1, DepartsAt, ArrivesAt, Code);

        Assert.Equal(expected, departure.Overlaps(DepartsAt.AddMinutes(fromMinutes), DepartsAt.AddMinutes(toMinutes)));
    }

    // ---- Den publika koden till passagerarsidan (US-4.2, MB-4) ----

    // Koden som skickas in sparas på avgången.
    [Fact]
    public void Constructor_ValidPublicCode_IsKept()
    {
        var departure = new Departure(routeId: 1, shipId: 1, DepartsAt, ArrivesAt, "xyz23456");

        Assert.Equal("xyz23456", departure.PublicCode);
    }

    // Fel längd, otillåtna tecken (stora bokstäver, 0, 1, l, o, mellanslag) och ingen kod alls nekas.
    [Theory]
    [InlineData("")]
    [InlineData("abc2345")]
    [InlineData("abcd23456")]
    [InlineData("ABCD2345")]
    [InlineData("abcd0345")]
    [InlineData("abcd1345")]
    [InlineData("abcl2345")]
    [InlineData("abco2345")]
    [InlineData("abc 2345")]
    [InlineData("abc/2345")]
    public void Constructor_InvalidPublicCode_ThrowsArgumentException(string publicCode)
    {
        Assert.Throws<ArgumentException>(() => new Departure(routeId: 1, shipId: 1, DepartsAt, ArrivesAt, publicCode));
    }

    // En slumpad kod har rätt längd och bara tillåtna tecken, så att den alltid går att skapa en avgång med.
    [Fact]
    public void NewPublicCode_IsAlwaysAValidCode()
    {
        for (var i = 0; i < 200; i++)
        {
            var code = Departure.NewPublicCode();

            Assert.Equal(Departure.PublicCodeLength, code.Length);
            Assert.All(code, character => Assert.Contains(character, Departure.PublicCodeAlphabet));
            Assert.Equal(code, new Departure(routeId: 1, shipId: 1, DepartsAt, ArrivesAt, code).PublicCode);
        }
    }

    // Koderna är slumpade: tusen koder i rad ger tusen olika. Med 850 miljarder möjliga koder
    // är chansen att testet faller av en slump ungefär en på två miljoner.
    [Fact]
    public void NewPublicCode_GivesDifferentCodes()
    {
        var codes = Enumerable.Range(0, 1000).Select(_ => Departure.NewPublicCode()).ToHashSet();

        Assert.Equal(1000, codes.Count);
    }
}
