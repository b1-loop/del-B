using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.UnitTests.Domain;

// Enhetstester för entiteten Category.
// De bevisar andra acceptanskriteriet i US-1.2: det finns ingen kategori som heter "Säkerhet" (KF-9).
public class CategoryTests
{
    // En vanlig kategori ska gå att skapa och spara sitt namn utan mellanslag i kanterna.
    [Fact]
    public void Constructor_ValidName_SetsTrimmedName()
    {
        // När: vi skapar kategorin Hytt med ett mellanslag efter.
        var category = new Category("Hytt ");

        // Så: namnet sparas utan mellanslaget.
        Assert.Equal("Hytt", category.Name);
    }

    // Kategorin "Säkerhet" ska nekas oavsett stora och små bokstäver och mellanslag.
    [Theory]
    [InlineData("Säkerhet")]
    [InlineData("säkerhet")]
    [InlineData("  SÄKERHET  ")]
    public void Constructor_SecurityName_ThrowsDomainException(string securityName)
    {
        // När och Så: att skapa kategorin ska kasta ett DomainException, alltså ett regelbrott.
        var exception = Assert.Throws<DomainException>(() => new Category(securityName));

        // Så: felets text ska hänvisa till säkerhetsrapporteringen, så att användaren vet vart frågan ska.
        Assert.Contains("säkerhetsrapporteringen", exception.Message);
    }
}
