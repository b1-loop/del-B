using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.UnitTests.Domain;

// Enhetstester för entiteten Workplace.
// De bevisar regeln att en arbetsplats alltid har ett namn,
// och att värdena som skickas in är de som sparas.
public class WorkplaceTests
{
    // En giltig arbetsplats ska skapas med exakt de värden vi skickar in.
    [Fact]
    public void Constructor_ValidValues_SetsProperties()
    {
        // När: vi skapar ett fartyg på rutt 1.
        var workplace = new Workplace(routeId: 1, WorkplaceType.Ship, "M/S Nordvåg");

        // Så: alla tre värdena ska ha sparats.
        Assert.Equal(1, workplace.RouteId);
        Assert.Equal(WorkplaceType.Ship, workplace.Type);
        Assert.Equal("M/S Nordvåg", workplace.Name);
    }

    // Mellanslag före och efter namnet ska tas bort,
    // så att samma arbetsplats inte kan få två olika stavningar.
    [Fact]
    public void Constructor_NameWithSurroundingSpaces_TrimsName()
    {
        // När: namnet har mellanslag i båda ändar.
        var workplace = new Workplace(routeId: 1, WorkplaceType.Terminal, "  Terminal Göteborg  ");

        // Så: namnet sparas utan dem.
        Assert.Equal("Terminal Göteborg", workplace.Name);
    }

    // En arbetsplats utan namn ska inte gå att skapa.
    // [Theory] kör testet en gång per [InlineData]: först med en tom sträng, sedan med bara mellanslag.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_BlankName_Throws(string blankName)
    {
        // När och Så: Assert.Throws kör koden i klamrarna och kräver att den kastar ett ArgumentException.
        // Om inget fel kastas blir testet rött.
        Assert.Throws<ArgumentException>(() => new Workplace(routeId: 1, WorkplaceType.Ship, blankName));
    }
}
