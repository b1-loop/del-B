using Serviceloggen.Application.Shifts;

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
}
