using Serviceloggen.Application.Issues;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för att hämta problem. Application säger här vad den behöver,
// och implementationen (IssueRepository) ligger i Infrastructure.
// Gränssnittet har bara de metoder som används. Fler läggs till när en story behöver dem.
public interface IIssueRepository
{
    // Hämtar de öppna problemen på en arbetsplats, återkommande först och sedan äldst först (US-1.4).
    // Stängda problem är aldrig med. Finns inga öppna problem blir listan tom, inte null.
    // Metoden kontrollerar inte vem som frågar. Det gör användningsfallet innan den anropas (US-5.2).
    // IReadOnlyList betyder att den som får listan kan läsa den men inte lägga till eller ta bort rader.
    Task<IReadOnlyList<OpenIssueItem>> GetOpenByWorkplaceAsync(int workplaceId);
}
