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

    // Svarar på om arbetsplatsen ligger på en rutt som användaren står som ansvarig för (US-5.2).
    // Svaret är false både när arbetsplatsen inte finns och när den ligger på någon annans rutt,
    // så den som frågar kan inte skilja de två fallen åt.
    // Metoden tittar inte på användarens roll. Den kontrollerar användningsfallet innan det anropar hit.
    Task<bool> IsOnRouteManagedByAsync(int workplaceId, int userId);

    // Svarar på om arbetsplatsen finns (#87). Admin får läsa på alla arbetsplatser, men bara på sådana som finns.
    Task<bool> ExistsAsync(int workplaceId);
    // Hämtar alla arbetsplatser på de rutter som användaren ansvarar för, med antalet öppna problem på var och en.
    // Sorterade på rutt, sedan fartyg före terminaler, sedan namn. Ansvarar användaren inte för någon rutt blir listan tom.
    Task<IReadOnlyList<WorkplaceSummary>> GetManagedByAsync(int userId);
    // Hämtar alla arbetsplatser som finns, med antalet öppna problem på var och en (#87). Samma form och ordning
    // som listan ovanför. Metoden kontrollerar inte vem som frågar. Det gör användningsfallet: bara admin får den.
    Task<IReadOnlyList<WorkplaceSummary>> GetAllAsync();
}
