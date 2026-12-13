using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Patterns;

namespace Serviceloggen.Application.Metrics;

// Användningsfallet för de två mätvärdena från Del A:s tekniska plan, för en rutt.
// Det avgör vem som får se dem och hämtar raderna. Själva uträkningen gör MetricsCalculator.
// Behörigheten är densamma som för mönstervyn: ruttens ansvariga (behörighetsmatrisen) och admin (#87).
public class MetricsService
{
    // Samma text oavsett varför det blev nej, så att svaret inte avslöjar vilka rutter som finns (MB-3).
    private const string NotAllowed = "Du har inte behörighet att se mätvärden för den här rutten.";

    // Frågan "får användaren läsa rutten?" ställs genom RouteAccess och IPatternRepository, precis som i mönstervyn.
    // Då kan mönstervyn och mätvärdena aldrig ge olika svar på samma fråga.
    private readonly IPatternRepository _routes;
    private readonly IMetricsRepository _metrics;

    public MetricsService(IPatternRepository routes, IMetricsRepository metrics)
    {
        _routes = routes;
        _metrics = metrics;
    }

    // Räknar fram mätvärdena för en rutt.
    // "utcNow" är tiden just nu. Den behövs för att avgöra om en okvitterad överlämning fortfarande kan hinna.
    // Kastar ForbiddenException om användaren varken är ruttansvarig för just den här rutten eller admin, eller om rutten inte finns.
    public async Task<RouteMetrics> GetRouteMetricsAsync(CurrentUser user, int routeId, DateTime utcNow)
    {
        // Får användaren läsa rutten? Samma regel som för mönstervyn, i RouteAccess:
        // ruttansvarig för sina egna rutter och admin för alla (#87).
        // Null betyder "finns inte" eller "inte din", och de två ger samma svar.
        var route = await RouteAccess.GetReadableRouteAsync(_routes, user, routeId);

        if (route is null)
        {
            throw new ForbiddenException(NotAllowed);
        }

        // Först nu, när allt är kontrollerat, hämtas raderna.
        var issues = await _metrics.GetIssuesOnRouteAsync(routeId);
        var handovers = await _metrics.GetHandoversOnRouteAsync(routeId);

        return new RouteMetrics(
            route.Id,
            route.Name,
            MetricsCalculator.RecurringPerMonth(issues),
            MetricsCalculator.AcknowledgedInTime(handovers, utcNow));
    }
}
