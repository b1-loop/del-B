using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för att skapa en token åt en inloggad användare.
// Application vet att den får en token, men inte att det är en JWT eller hur den signeras.
// Implementationen (JwtTokenService) ligger i Infrastructure.
public interface ITokenService
{
    // Skapar en token för användaren. utcNow är tiden just nu i UTC.
    // Den skickas in, i stället för att läsas inne i metoden, så att giltighetstiden går att testa.
    AccessToken CreateToken(User user, DateTime utcNow);
}

// Det som inloggningen lämnar tillbaka: själva token och när den slutar gälla (UTC).
// En "record" är en liten klass som bara bär data. Värdena sätts när den skapas och kan inte ändras sedan.
public record AccessToken(string Value, DateTime ExpiresAt);
