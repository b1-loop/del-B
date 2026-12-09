namespace Serviceloggen.Application.Abstractions;

// Namnen på uppgifterna (claims) som står i en token.
// De ligger på ett ställe, så att den som skapar en token och den som läser den
// alltid använder samma namn. Ett stavfel på ena sidan hade annars gett en roll som aldrig hittas.
public static class TokenClaims
{
    // Användarens id. "sub" (subject) är standardnamnet i JWT för vem token gäller.
    public const string UserId = "sub";

    // Användarens namn, så att appen kan visa vem som är inloggad.
    public const string Name = "name";

    // Rollen, t.ex. "ShiftLeader". Avgör vad användaren får göra.
    public const string Role = "role";

    // Arbetsplatsens id. Avgör vilka problem användaren får se (US-5.2).
    // Saknas för ruttansvarig och admin, som inte hör till en arbetsplats.
    public const string WorkplaceId = "workplace_id";
}
