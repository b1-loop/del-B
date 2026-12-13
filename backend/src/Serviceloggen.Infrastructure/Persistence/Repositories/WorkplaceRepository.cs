using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Workplaces;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Infrastructure.Persistence.Repositories;

// Hämtar uppgifter om arbetsplatser ur databasen med EF Core. Uppfyller kontraktet IWorkplaceRepository från Application.
public class WorkplaceRepository : IWorkplaceRepository
{
    private readonly AppDbContext _db;

    public WorkplaceRepository(AppDbContext db)
    {
        _db = db;
    }

    // Hämtar översikten för en arbetsplats i två frågor: först arbetsplatsen med ruttens namn,
    // sedan avgången som pågår vid tidpunkten. Två korta frågor är lättare att läsa än en lång.
    public async Task<WorkplaceOverview?> GetOverviewAsync(int workplaceId, DateTime utcNow)
    {
        // Fråga 1: arbetsplatsen, med ruttens namn uppslaget via RouteId.
        // "select new { ... }" skapar en tillfällig typ utan namn med just de här fyra värdena.
        var workplace = await (
            from w in _db.Workplaces
            join route in _db.Routes on w.RouteId equals route.Id
            where w.Id == workplaceId
            select new { w.Id, w.Name, w.Type, RouteName = route.Name })
            .SingleOrDefaultAsync();

        if (workplace is null)
        {
            return null;
        }

        // Fråga 2: avgången som pågår just nu, alltså från avgångstid fram till men inte med ankomsttid.
        // Det är samma regel som Departure.IsOngoingAt. Den skrivs ut här eftersom databasen inte kan köra
        // en C#-metod: EF Core behöver villkoret i en form som går att översätta till SQL.
        // För en terminal finns aldrig någon träff, eftersom ShipId alltid pekar på ett fartyg.
        // FirstOrDefaultAsync lämnar null när ingen avgång pågår, t.ex. när fartyget ligger i hamn.
        var ongoingDeparture = await _db.Departures
            .Where(departure => departure.ShipId == workplaceId
                && departure.DepartsAt <= utcNow
                && utcNow < departure.ArrivesAt)
            .OrderBy(departure => departure.DepartsAt)
            .Select(departure => new OngoingDeparture(departure.Id, departure.DepartsAt, departure.ArrivesAt, departure.PublicCode))
            .FirstOrDefaultAsync();

        return new WorkplaceOverview(workplace.Id, workplace.Name, workplace.Type, workplace.RouteName, ongoingDeparture);
    }

    // Svarar på om arbetsplatsen ligger på en rutt som användaren ansvarar för (US-5.2).
    // Arbetsplatsen kopplas ihop med raderna i RouteManagers som har samma rutt.
    // Finns det minst en sådan rad för den här användaren är svaret ja.
    public async Task<bool> IsOnRouteManagedByAsync(int workplaceId, int userId)
    {
        var matches =
            from workplace in _db.Workplaces
            join routeManager in _db.RouteManagers on workplace.RouteId equals routeManager.RouteId
            where workplace.Id == workplaceId && routeManager.UserId == userId
            select workplace.Id;

        // AnyAsync frågar bara "finns det någon rad?". Databasen kan sluta leta vid första träffen.
        return await matches.AnyAsync();
    }

    // Svarar på om arbetsplatsen finns (#87). AnyAsync frågar bara "finns det någon rad?" och hämtar ingen data.
    public async Task<bool> ExistsAsync(int workplaceId)
    {
        return await _db.Workplaces.AnyAsync(workplace => workplace.Id == workplaceId);
    }

    // Hämtar arbetsplatserna på de rutter som användaren ansvarar för (US-5.2).
    // Samma koppling som i IsOnRouteManagedByAsync, men här lämnas arbetsplatserna tillbaka i stället för ett ja eller nej.
    public async Task<IReadOnlyList<WorkplaceSummary>> GetManagedByAsync(int userId)
    {
        // Urvalet: arbetsplatser vars rutt har en rad i RouteManagers för just den här användaren.
        var managed = _db.Workplaces.Where(workplace =>
            _db.RouteManagers.Any(routeManager => routeManager.RouteId == workplace.RouteId && routeManager.UserId == userId));

        return await ToSummariesAsync(managed);
    }

    // Hämtar alla arbetsplatser som finns (#87). Urvalet är hela tabellen. Vem som får fråga avgör användningsfallet.
    public async Task<IReadOnlyList<WorkplaceSummary>> GetAllAsync()
    {
        return await ToSummariesAsync(_db.Workplaces);
    }

    // Gör om ett urval av arbetsplatser till rader i listan, med ruttens namn och antalet öppna problem.
    // De två metoderna ovanför skiljer sig bara i urvalet. Resten står här, på ett ställe,
    // så att ruttansvarigs och admins listor alltid har samma form och samma ordning.
    // IQueryable är en fråga som inte har körts än. Den går att bygga vidare på, och körs först vid ToListAsync.
    private async Task<IReadOnlyList<WorkplaceSummary>> ToSummariesAsync(IQueryable<Workplace> workplaces)
    {
        var query =
            from workplace in workplaces
            join route in _db.Routes on workplace.RouteId equals route.Id
            // Typen sparas som text i databasen, och "Ship" kommer före "Terminal" i bokstavsordning.
            orderby route.Name, workplace.Type, workplace.Name
            select new WorkplaceSummary(
                workplace.Id,
                workplace.Name,
                workplace.Type,
                route.Id,
                route.Name,
                // En fråga inuti frågan: räkna de öppna problemen på just den här arbetsplatsen.
                // Databasen gör det för varje rad i samma SQL-fråga, så det blir inget extra anrop per arbetsplats.
                _db.Issues.Count(issue => issue.WorkplaceId == workplace.Id && issue.Status == IssueStatus.Open));

        return await query.ToListAsync();
    }
}
