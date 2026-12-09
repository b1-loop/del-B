using Microsoft.AspNetCore.Identity;
using Serviceloggen.Application.Abstractions;

namespace Serviceloggen.Infrastructure.Security;

// Hashar och kontrollerar lösenord med Microsofts PasswordHasher.
// Klassen ligger i Infrastructure, eftersom valet av algoritm är teknik och ska gå att byta.
// ": IPasswordHasher" betyder att klassen uppfyller kontraktet från Application.
public class IdentityPasswordHasher : IPasswordHasher
{
    // Microsofts klass kräver ett användarobjekt som första argument men använder det inte i uträkningen.
    // Vi ger den därför ett tomt platshållarobjekt.
    private static readonly object NoUser = new();

    // Klassen som gör själva jobbet. Den lägger till ett slumpat salt för varje lösenord
    // och kör uträkningen många tusen varv, så att hasharna är dyra att gissa sig till.
    private readonly PasswordHasher<object> _hasher = new();

    // Räknar ut en hash. Saltet bakas in i den färdiga texten, så bara en kolumn behövs i databasen.
    public string Hash(string password)
    {
        return _hasher.HashPassword(NoUser, password);
    }

    // Kontrollerar ett lösenord mot en sparad hash.
    public bool Verify(string passwordHash, string password)
    {
        var result = _hasher.VerifyHashedPassword(NoUser, passwordHash, password);

        // Resultatet har tre lägen: fel, rätt, och "rätt men hashen bör räknas om med nyare inställningar".
        // Allt utom fel betyder att lösenordet stämmer.
        return result != PasswordVerificationResult.Failed;
    }
}
