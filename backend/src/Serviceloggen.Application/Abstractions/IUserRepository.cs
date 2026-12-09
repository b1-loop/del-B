using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för att hämta användare. Application säger här vad den behöver,
// utan att veta att svaret kommer från PostgreSQL via EF Core.
// Implementationen (UserRepository) ligger i Infrastructure.
// Gränssnittet har bara de metoder som används. Fler läggs till när en story behöver dem.
public interface IUserRepository
{
    // Hämtar användaren med ett visst anställningsnummer, eller null om ingen sådan finns.
    // Frågetecknet i "User?" betyder att svaret kan saknas, så den som anropar måste hantera det.
    Task<User?> GetByEmployeeNumberAsync(string employeeNumber);

    // Sparar de ändringar som har gjorts på användare som hämtats genom det här repositoryt,
    // t.ex. att ett misslyckat inloggningsförsök har räknats (MB-6).
    Task SaveChangesAsync();
}
