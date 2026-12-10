using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Patterns;

// Användningsfallet för mönstervyn (US-3.2): antal problem per kategori och de mest återkommande platserna på en rutt.
// Det har en egen behörighetsregel. Mönster gäller en hel rutt, och bara ruttens ansvariga får se dem (behörighetsmatrisen).
public class PatternService
{
    // Samma text oavsett varför det blev nej, så att svaret inte avslöjar vilka rutter och arbetsplatser som finns (MB-3).
    private const string NotAllowed = "Du har inte behörighet att se mönster för den här rutten.";

    // Så många platser visas som mest i "Mest återkommande".
    public const int MaxRecurringLocations = 5;

    // En plats måste ha loggats minst så här många gånger under perioden för att räknas som återkommande.
    public const int MinTimesToBeRecurring = 2;

    private readonly IPatternRepository _patterns;

    public PatternService(IPatternRepository patterns)
    {
        _patterns = patterns;
    }

    // Räknar fram mönstren för en rutt.
    // "workplaceId" begränsar till en arbetsplats på rutten (US-3.2, andra kriteriet). Null betyder hela rutten.
    // "fromUtc" är periodens början. Null betyder ingen gräns bakåt.
    // Kastar ForbiddenException om användaren inte är ruttansvarig för just den här rutten,
    // om rutten inte finns, eller om arbetsplatsen inte ligger på rutten.
    public async Task<RoutePatterns> GetRoutePatternsAsync(CurrentUser user, int routeId, int? workplaceId, DateTime? fromUtc)
    {
        // 1. Rollen står i token, så den kontrolleras först och utan att databasen tillfrågas.
        if (user.Role != UserRole.RouteManager)
        {
            throw new ForbiddenException(NotAllowed);
        }

        // 2. Rollen räcker inte. Användaren måste också stå som ansvarig för just den här rutten.
        //    Null betyder "finns inte" eller "inte din", och de två ger samma svar.
        var route = await _patterns.GetRouteManagedByAsync(routeId, user.Id);

        if (route is null)
        {
            throw new ForbiddenException(NotAllowed);
        }

        // 3. Filtret får bara peka på en arbetsplats på den här rutten. Annars hade en ruttansvarig kunnat
        //    skriva in id:t för en arbetsplats på någon annans rutt och få se dess problem.
        if (workplaceId is not null && !route.Workplaces.Any(workplace => workplace.Id == workplaceId))
        {
            throw new ForbiddenException(NotAllowed);
        }

        // Först nu, när allt är kontrollerat, hämtas problemen.
        var issues = await _patterns.GetLoggedOnRouteAsync(routeId, workplaceId, fromUtc);

        // 4. Antal per kategori. GroupBy lägger problemen i högar, en per kategorinamn, och varje hög räknas.
        //    Flest först. Vid lika antal avgör namnet, så att ordningen alltid blir densamma.
        var perCategory = issues
            .GroupBy(issue => issue.CategoryName)
            .Select(group => new CategoryCount(group.Key, group.Count()))
            .OrderByDescending(category => category.Count)
            .ThenBy(category => category.CategoryName, StringComparer.Ordinal)
            .ToList();

        // 5. Mest återkommande. Här är en hög "samma arbetsplats, samma kategori och samma plats".
        //    Domänen avgör vad som är samma plats: "hytt  7312" och "Hytt 7312" hamnar i samma hög.
        //    Bara högar med minst två problem är med, och högst fem visas.
        var mostRecurring = issues
            .GroupBy(issue => (issue.WorkplaceId, issue.CategoryName, Location: Issue.NormalizeLocation(issue.Location)))
            .Where(group => group.Count() >= MinTimesToBeRecurring)
            .Select(group => new RecurringLocation(
                // Problemen kommer äldst först, så Last är den senaste stavningen.
                group.Last().Location,
                group.Key.CategoryName,
                group.Key.WorkplaceId,
                group.Last().WorkplaceName,
                group.Count()))
            .OrderByDescending(location => location.Count)
            .ThenBy(location => location.WorkplaceName, StringComparer.Ordinal)
            .ThenBy(location => location.Location, StringComparer.Ordinal)
            .Take(MaxRecurringLocations)
            .ToList();

        return new RoutePatterns(route.Id, route.Name, route.Workplaces, issues.Count, perCategory, mostRecurring);
    }
}
