using Serviceloggen.Domain.Entities;

namespace Serviceloggen.UnitTests.Domain;

// Enhetstester för entiteten Route.
// De bevisar att en rutt alltid har ett namn och att namnet sparas utan mellanslag i kanterna.
public class RouteTests
{
    // En giltig rutt ska spara sitt namn, utan mellanslag före och efter.
    [Fact]
    public void Constructor_ValidName_SetsTrimmedName()
    {
        // När: vi skapar en rutt med mellanslag runt namnet.
        var route = new Route("  Göteborg–Frederikshavn ");

        // Så: namnet sparas utan dem.
        Assert.Equal("Göteborg–Frederikshavn", route.Name);
    }

    // En rutt utan namn ska inte gå att skapa. Testet körs en gång per [InlineData].
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_BlankName_Throws(string blankName)
    {
        // När och Så: att skapa rutten ska kasta ett ArgumentException.
        Assert.Throws<ArgumentException>(() => new Route(blankName));
    }
}
