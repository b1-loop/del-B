using Serviceloggen.Domain.Entities;

namespace Serviceloggen.UnitTests.Domain;

// Enhetstester för entiteten RouteManager, kopplingen mellan en rutt och en ruttansvarig (US-5.2).
public class RouteManagerTests
{
    // En koppling sparar vilken rutt och vilken användare den gäller.
    [Fact]
    public void Constructor_ValidIds_KeepsRouteAndUser()
    {
        var routeManager = new RouteManager(routeId: 3, userId: 7);

        Assert.Equal(3, routeManager.RouteId);
        Assert.Equal(7, routeManager.UserId);
    }

    // En koppling till en rutt eller användare som inte är sparad än (id 0) ska nekas direkt.
    [Theory]
    [InlineData(0, 7)]
    [InlineData(3, 0)]
    [InlineData(-1, 7)]
    public void Constructor_IdThatIsNotSaved_Throws(int routeId, int userId)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RouteManager(routeId, userId));
    }
}
