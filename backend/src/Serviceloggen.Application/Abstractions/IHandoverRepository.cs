using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för att spara och hämta överlämningar. Implementationen (HandoverRepository) ligger i Infrastructure.
// Gränssnittet har bara de metoder som används. Fler läggs till när en story behöver dem.
public interface IHandoverRepository
{
    // Sant om skiftet redan har lämnats över. Ett skift kan bara lämnas över en gång.
    Task<bool> ExistsForShiftAsync(int shiftId);

    // Sparar en ny överlämning tillsammans med listan över problemen som följde med (US-2.1).
    // Efter anropet har överlämningen fått sitt id från databasen.
    // Metoden kontrollerar inte vem som sparar. Det gör användningsfallet innan den anropas.
    Task AddAsync(Handover handover);
}
