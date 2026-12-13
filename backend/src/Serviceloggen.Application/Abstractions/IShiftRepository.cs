using Serviceloggen.Application.Shifts;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för att hämta skift. Application säger här vad den behöver,
// och implementationen (ShiftRepository) ligger i Infrastructure.
// Gränssnittet har bara de metoder som används. Fler läggs till när en story behöver dem.
public interface IShiftRepository
{
    // Hämtar skiftet som skiftledaren har vid en viss tidpunkt, alltså det där hen står som skiftledare
    // och tidpunkten ligger från och med starten fram till, men inte med, slutet (samma regel som Shift.IsOngoingAt).
    // Svaret är null om skiftledaren inte har något skift då.
    // Metoden kontrollerar inte vem som frågar. Det gör användningsfallet innan den anropas.
    Task<OngoingShift?> GetOngoingForLeaderAsync(int shiftLeaderId, DateTime utcNow);

    // Hämtar ett skift som entitet, eller null om det inte finns.
    // Entiteten behövs för att fråga den om vem som är skiftledare och om skiftet pågår (Shift.IsOngoingAt).
    Task<Shift?> GetByIdAsync(int shiftId);

    // Hämtar id för nästa skift på arbetsplatsen: det skift som börjar tidigast vid eller efter den angivna tidpunkten.
    // Svaret är null om inget sådant skift är inlagt (UC-3, felflöde 5a).
    Task<int?> GetNextShiftIdAsync(int workplaceId, DateTime fromUtc);

    // Hämtar skiftet som pågick på arbetsplatsen vid en viss tidpunkt, eller null om inget skift pågick då.
    // Det används för regeln "samma skift" när någon rättar sitt eget problem (US-1.8, MB-7).
    Task<Shift?> GetAtAsync(int workplaceId, DateTime atUtc);
}
