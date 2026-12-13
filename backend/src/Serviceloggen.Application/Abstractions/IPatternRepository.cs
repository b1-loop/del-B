using Serviceloggen.Application.Patterns;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för det som mönstervyn behöver ur databasen (US-3.2). Implementationen (PatternRepository) ligger i Infrastructure.
// Metoderna räknar ingenting. De lämnar rader, och PatternService räknar, eftersom regeln för "samma plats" finns i domänen.
public interface IPatternRepository
{
    // Hämtar rutten med sina arbetsplatser, men bara om användaren står som ansvarig för den.
    // Svaret är null både när rutten inte finns och när den är någon annans,
    // så den som frågar kan inte skilja de två fallen åt (MB-3).
    // Metoden tittar inte på användarens roll. Den kontrollerar användningsfallet innan det anropar hit.
    Task<ManagedRoute?> GetRouteManagedByAsync(int routeId, int userId);
    // Hämtar rutten med sina arbetsplatser, oavsett vem som ansvarar för den (#87). Svaret är null om rutten inte finns.
    // Metoden kontrollerar inte vem som frågar. Det gör RouteAccess: bara admin får en rutt den här vägen.
    Task<ManagedRoute?> GetRouteAsync(int routeId);

    // Hämtar problemen som har loggats på ruttens arbetsplatser, öppna som stängda, äldst först.
    // "workplaceId" begränsar till en arbetsplats. Null betyder alla på rutten.
    // "fromUtc" är periodens början. Null betyder ingen gräns bakåt.
    // Metoden kontrollerar inte vem som frågar. Det gör användningsfallet innan det anropar hit.
    Task<IReadOnlyList<LoggedIssue>> GetLoggedOnRouteAsync(int routeId, int? workplaceId, DateTime? fromUtc);
}
