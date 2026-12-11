using Serviceloggen.Application.Admin;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för admin-delens frågor om användare (#85).
// Det ligger för sig, skilt från IUserRepository som inloggningen använder,
// så att inloggningen inte får metoder för att lista och skapa konton som den inte behöver.
// Implementationen ligger i Infrastructure.
public interface IAdminUserRepository
{
    // Alla användare i ordning efter anställningsnummer, med arbetsplatsens namn. Utan lösenord och hash.
    Task<IReadOnlyList<AdminUser>> GetUsersAsync();

    // Alla arbetsplatser, fartyg och terminaler, i namnordning.
    Task<IReadOnlyList<AdminWorkplace>> GetWorkplacesAsync();

    // En arbetsplats, eller null om den inte finns.
    Task<AdminWorkplace?> GetWorkplaceAsync(int workplaceId);

    // Finns det redan en användare med det här anställningsnumret?
    Task<bool> EmployeeNumberExistsAsync(string employeeNumber);

    // Sparar en ny användare. Om någon annan hann lägga in samma anställningsnummer emellan
    // kastar metoden ConflictException, eftersom databasen kräver att numret är unikt.
    Task AddAsync(User user);
}
