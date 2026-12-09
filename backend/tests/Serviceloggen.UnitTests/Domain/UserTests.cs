using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.UnitTests.Domain;

// Enhetstester för entiteten User.
// De bevisar regeln från ER-diagrammet: personal och skiftledare har en arbetsplats,
// ruttansvarig och admin har ingen. Behörigheten i US-5.2 bygger på den kopplingen.
public class UserTests
{
    // En påhittad hash som räcker för testerna. Här testas inte själva hashningen.
    private const string FakeHash = "en-pahittad-hash";

    // En servicevärd med arbetsplats ska gå att skapa och spara sina värden.
    [Fact]
    public void Constructor_StaffWithWorkplace_SetsProperties()
    {
        // När: vi skapar Ida som personal på arbetsplats 1.
        var user = new User("1001", "Ida", UserRole.Staff, workplaceId: 1, FakeHash);

        // Så: värdena ska ha sparats.
        Assert.Equal("1001", user.EmployeeNumber);
        Assert.Equal("Ida", user.Name);
        Assert.Equal(UserRole.Staff, user.Role);
        Assert.Equal(1, user.WorkplaceId);
    }

    // Personal och skiftledare utan arbetsplats ska nekas.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public void Constructor_WorkplaceRoleWithoutWorkplace_Throws(UserRole role)
    {
        // När och Så: att skapa användaren utan arbetsplats ska kasta ett fel.
        Assert.Throws<ArgumentException>(() => new User("1001", "Ida", role, workplaceId: null, FakeHash));
    }

    // Ruttansvarig och admin med arbetsplats ska nekas.
    [Theory]
    [InlineData(UserRole.RouteManager)]
    [InlineData(UserRole.Admin)]
    public void Constructor_RoleWithoutWorkplaceGivenWorkplace_Throws(UserRole role)
    {
        // När och Så: att ge en sådan användare en arbetsplats ska kasta ett fel.
        Assert.Throws<ArgumentException>(() => new User("3001", "Sara", role, workplaceId: 1, FakeHash));
    }
}
