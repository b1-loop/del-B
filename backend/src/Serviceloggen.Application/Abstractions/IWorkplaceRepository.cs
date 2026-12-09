using Serviceloggen.Application.Workplaces;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för att hämta uppgifter om arbetsplatser. Implementationen (WorkplaceRepository) ligger i Infrastructure.
// Gränssnittet har bara de metoder som används. Fler läggs till när en story behöver dem.
public interface IWorkplaceRepository
{
    // Hämtar översikten för en arbetsplats: namn, typ, rutt och den avgång som pågår vid tidpunkten utcNow.
    // "Pågår" betyder från avgångstid till ankomsttid, samma regel som Departure.IsOngoingAt.
    // Svaret är null om arbetsplatsen inte finns.
    Task<WorkplaceOverview?> GetOverviewAsync(int workplaceId, DateTime utcNow);
}
