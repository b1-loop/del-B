namespace Serviceloggen.Application.Auth;

// Det som en lyckad inloggning lämnar tillbaka (en DTO).
// Den innehåller bara det som appen behöver för att visa rätt startvy (US-5.1):
// token, vem som loggade in, rollen och arbetsplatsen. Lösenordets hash följer aldrig med,
// vilket den hade gjort om vi lämnade ut hela User-entiteten.
public record LoginResult(
    // Själva token, som appen skickar med i varje anrop efter inloggningen.
    string AccessToken,

    // När token slutar gälla, i UTC.
    DateTime ExpiresAt,

    // Användarens namn, så att appen kan visa vem som är inloggad.
    string Name,

    // Rollen som text, t.ex. "ShiftLeader".
    string Role,

    // Arbetsplatsens id. Saknas för ruttansvarig och admin.
    int? WorkplaceId);
