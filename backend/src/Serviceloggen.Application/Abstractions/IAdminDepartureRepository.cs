using Serviceloggen.Application.Admin;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för det som admin gör med avgångar (#49). Implementeras i Infrastructure.
// Det är ett eget kontrakt och inte en del av IWorkplaceRepository, så att det syns på ett ställe
// vad admin-delen kan göra med databasen.
public interface IAdminDepartureRepository
{
    // Alla fartyg, i namnordning. Terminaler finns inte med: bara fartyg har avgångar.
    Task<IReadOnlyList<AdminShip>> GetShipsAsync();

    // Ett fartyg. Svarar null om arbetsplatsen inte finns eller är en terminal.
    Task<AdminShip?> GetShipAsync(int workplaceId);

    // Fartygets avgångar som inte har kommit fram vid tidpunkten, alltså pågående och kommande.
    Task<IReadOnlyList<Departure>> GetByShipEndingAfterAsync(int shipId, DateTime utc);

    // Alla fartygs pågående och kommande avgångar, tidigast först.
    Task<IReadOnlyList<AdminDeparture>> GetEndingAfterAsync(DateTime utc);

    // Sparar en ny avgång. Efteråt har avgången fått sitt id.
    Task AddAsync(Departure departure);
}