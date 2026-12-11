using Serviceloggen.Application.Metrics;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för det som mätvärdena behöver ur databasen. Implementationen (MetricsRepository) ligger i Infrastructure.
// Metoderna räknar ingenting. De lämnar rader, och MetricsCalculator räknar.
// Ingen av dem kontrollerar vem som frågar. Det gör MetricsService innan den anropar hit.
public interface IMetricsRepository
{
    // Hämtar alla problem som har loggats på ruttens arbetsplatser, öppna som stängda (mätvärde 1).
    Task<IReadOnlyList<MeasuredIssue>> GetIssuesOnRouteAsync(int routeId);

    // Hämtar alla överlämningar från skift på ruttens arbetsplatser, kvitterade som okvitterade (mätvärde 2).
    Task<IReadOnlyList<MeasuredHandover>> GetHandoversOnRouteAsync(int routeId);
}
