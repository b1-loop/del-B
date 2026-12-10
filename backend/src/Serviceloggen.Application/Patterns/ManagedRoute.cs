namespace Serviceloggen.Application.Patterns;

// En rutt som en viss användare ansvarar för, med ruttens arbetsplatser (US-3.2).
// Det är svaret på frågan "får den här användaren se den här ruttens mönster, och vilka arbetsplatser hör dit?".
// IPatternRepository lämnar den till PatternService. Den går inte ut ur API:t som den är.
public record ManagedRoute(int Id, string Name, IReadOnlyList<RouteWorkplace> Workplaces);

// Ett problem som loggades under perioden, med bara det som mönstren behöver.
// PatternService får en lista av dem och räknar per kategori och per plats.
public record LoggedIssue(
    int WorkplaceId,
    string WorkplaceName,
    string CategoryName,
    // Platsen så som den skrevs, t.ex. "hytt  7312". Att avgöra vad som är samma plats är domänens sak.
    string Location);
