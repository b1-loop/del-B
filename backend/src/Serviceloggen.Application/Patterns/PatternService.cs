using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Application.Patterns;

// Användningsfallet för mönstervyn (US-3.2): antal problem per kategori, och för varje arbetsplats på rutten de fem vanligaste återkommande problemen (S4).
// Det har en egen behörighetsregel, i RouteAccess. Mönster gäller en hel rutt: ruttens ansvariga får se dem (behörighetsmatrisen), och admin (#87).
public class PatternService
{
    // Samma text oavsett varför det blev nej, så att svaret inte avslöjar vilka rutter och arbetsplatser som finns (MB-3).
    private const string NotAllowed = "Du har inte behörighet att se mönster för den här rutten.";

    // Så många platser visas som mest i varje arbetsplats lista (S4).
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
    // Kastar ForbiddenException om användaren varken är ruttansvarig för just den här rutten eller admin,
    // om rutten inte finns, eller om arbetsplatsen inte ligger på rutten.
    public async Task<RoutePatterns> GetRoutePatternsAsync(CurrentUser user, int routeId, int? workplaceId, DateTime? fromUtc)
    {
        // 1 och 2. Får användaren läsa rutten? RouteAccess avgör det: ruttansvarig för sina egna rutter och admin för alla.
        //    Personal och skiftledare nekas på rollen, utan att databasen tillfrågas.
        //    Null betyder "finns inte" eller "inte din", och de två ger samma svar.
        var route = await RouteAccess.GetReadableRouteAsync(_patterns, user, routeId);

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

        // 5. Vilka arbetsplatser ska ha en lista? Alla på rutten, eller bara den som filtret pekar på.
        //    De kommer från rutten och inte från problemen, så att en arbetsplats utan problem också får sin rubrik.
        var shownWorkplaces = workplaceId is null
            ? route.Workplaces
            : route.Workplaces.Where(workplace => workplace.Id == workplaceId).ToList();

        // 6. De vanligaste återkommande problemen, en lista per arbetsplats (S4).
        //    Select gör om varje arbetsplats till arbetsplatsen med sin lista.
        var recurringPerWorkplace = shownWorkplaces
            .Select(workplace => new WorkplaceRecurring(workplace.Id, workplace.Name, MostRecurringAt(workplace.Id, issues)))
            .ToList();

        return new RoutePatterns(route.Id, route.Name, route.Workplaces, issues.Count, perCategory, recurringPerWorkplace);
    }

    // Räknar fram de vanligaste återkommande problemen på en arbetsplats: högst fem, flest först.
    // Metoden är "static" eftersom den bara räknar på det den får in och inte behöver något ur klassen.
    private static List<RecurringLocation> MostRecurringAt(int workplaceId, IReadOnlyList<LoggedIssue> issues)
    {
        return issues
            // Bara den här arbetsplatsens problem. Samma hyttnummer på ett annat fartyg räknas alltså aldrig hit.
            .Where(issue => issue.WorkplaceId == workplaceId)
            // En hög är "samma kategori och samma plats". Domänen avgör vad som är samma plats:
            // "hytt  7312" och "Hytt 7312" hamnar i samma hög.
            .GroupBy(issue => (issue.CategoryName, Location: Issue.NormalizeLocation(issue.Location)))
            // Bara högar med minst två problem är återkommande.
            .Where(group => group.Count() >= MinTimesToBeRecurring)
            .Select(group => new RecurringLocation(
                // Problemen kommer äldst först, så Last är den senaste stavningen.
                group.Last().Location,
                group.Key.CategoryName,
                group.Count()))
            // Flest först. Vid lika antal avgör platsen och sedan kategorin, så att ordningen alltid blir densamma.
            .OrderByDescending(location => location.Count)
            .ThenBy(location => location.Location, StringComparer.Ordinal)
            .ThenBy(location => location.CategoryName, StringComparer.Ordinal)
            // Take klipper listan vid fem. Det görs sist, efter sorteringen, så att det är de fem vanligaste som blir kvar.
            .Take(MaxRecurringLocations)
            .ToList();
    }
}
