using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Metrics;

// Användningsfallet för de två mätvärdena från Del A:s tekniska plan, för en rutt.
// Det avgör vem som får se dem och hämtar raderna. Själva uträkningen gör MetricsCalculator.
// Behörigheten är densamma som för mönstervyn: bara ruttens ansvariga (behörighetsmatrisen).
public class MetricsService
{
    // Samma text oavsett varför det blev nej, så att svaret inte avslöjar vilka rutter som finns (MB-3).
    private const string NotAllowed = "Du har inte behörighet att se mätvärden för den här rutten.";

    // Frågan "ansvarar användaren för rutten?" finns redan i IPatternRepository, och den återanvänds här.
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
    // Kastar ForbiddenException om användaren inte är ruttansvarig för just den här rutten, eller om rutten inte finns.
    public async Task<RouteMetrics> GetRouteMetricsAsync(CurrentUser user, int routeId, DateTime utcNow)
    {
        // 1. Rollen står i token, så den kontrolleras först och utan att databasen tillfrågas.
        if (user.Role != UserRole.RouteManager)
        {
            throw new ForbiddenException(NotAllowed);
        }

        // 2. Rollen räcker inte. Användaren måste också stå som ansvarig för just den här rutten.
        //    Null betyder "finns inte" eller "inte din", och de två ger samma svar.
        var route = await _routes.GetRouteManagedByAsync(routeId, user.Id);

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
