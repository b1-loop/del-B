using Serviceloggen.Infrastructure.Security;

namespace Serviceloggen.IntegrationTests.Security;

// Tester för lösenordshashningen i Infrastructure.
// De ligger i det här testprojektet eftersom det är det enda som når Infrastructure.
// Enhetstestprojektet refererar medvetet bara Domain och Application.
// Lösenorden här är påhittade och används inte av något konto.
public class IdentityPasswordHasherTests
{
    private readonly IdentityPasswordHasher _hasher = new();

    // Hashen får aldrig vara lösenordet i klartext, och rätt lösenord ska godkännas mot den.
    [Fact]
    public void Hash_ThenVerifyWithSamePassword_ReturnsTrue()
    {
        // När: vi hashar ett lösenord.
        var hash = _hasher.Hash("Testlosen-123");

        // Så: hashen innehåller inte lösenordet, och samma lösenord godkänns.
        Assert.DoesNotContain("Testlosen-123", hash);
        Assert.True(_hasher.Verify(hash, "Testlosen-123"));
    }

    // Ett felaktigt lösenord ska nekas (US-5.1, andra kriteriet bygger på det).
    [Fact]
    public void Verify_WrongPassword_ReturnsFalse()
    {
        // Givet: hashen av ett lösenord.
        var hash = _hasher.Hash("Testlosen-123");

        // När och Så: ett annat lösenord godkänns inte, inte heller ett som bara skiljer i en bokstavs storlek.
        Assert.False(_hasher.Verify(hash, "Fel-losen-456"));
        Assert.False(_hasher.Verify(hash, "testlosen-123"));
    }

    // Samma lösenord ska ge olika hashar varje gång, eftersom varje hash får ett eget slumpat salt.
    // Då syns det inte i databasen om två användare har samma lösenord.
    [Fact]
    public void Hash_SamePasswordTwice_GivesDifferentHashes()
    {
        // När: vi hashar samma lösenord två gånger.
        var firstHash = _hasher.Hash("Testlosen-123");
        var secondHash = _hasher.Hash("Testlosen-123");

        // Så: hasharna är olika, men båda godkänner lösenordet.
        Assert.NotEqual(firstHash, secondHash);
        Assert.True(_hasher.Verify(firstHash, "Testlosen-123"));
        Assert.True(_hasher.Verify(secondHash, "Testlosen-123"));
    }
}
