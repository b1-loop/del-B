using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Patterns;

namespace Serviceloggen.Infrastructure.Persistence.Repositories;

// Hämtar det som mönstervyn behöver ur databasen med EF Core (US-3.2). Uppfyller kontraktet IPatternRepository från Application.
// Här räknas ingenting. Frågorna lämnar rader, och PatternService räknar.
public class PatternRepository : IPatternRepository
{
    private readonly AppDbContext _db;

    public PatternRepository(AppDbContext db)
    {
        _db = db;
    }

    // Hämtar rutten med sina arbetsplatser, men bara om användaren står som ansvarig för den.
    // Det görs med två frågor: först rutten, sedan dess arbetsplatser.
    public async Task<ManagedRoute?> GetRouteManagedByAsync(int routeId, int userId)
    {
        // Fråga 1: rutten, kopplad till raden i RouteManagers som säger att användaren ansvarar för den.
        // Finns ingen sådan rad blir det ingen träff, och svaret blir null. Det gäller både en rutt som inte finns
        // och en rutt som är någon annans.
        var route = await (
            from r in _db.Routes
            join routeManager in _db.RouteManagers on r.Id equals routeManager.RouteId
            where r.Id == routeId && routeManager.UserId == userId
            select new { r.Id, r.Name })
            .SingleOrDefaultAsync();

        if (route is null)
        {
            return null;
        }

        return new ManagedRoute(route.Id, route.Name, await WorkplacesOnAsync(routeId));
    }

    // Hämtar rutten med sina arbetsplatser, oavsett vem som ansvarar för den (#87). Null om rutten inte finns.
    // Skillnaden mot metoden ovanför är att kopplingen till RouteManagers saknas.
    public async Task<ManagedRoute?> GetRouteAsync(int routeId)
    {
        var route = await _db.Routes
            .Where(r => r.Id == routeId)
            .Select(r => new { r.Id, r.Name })
            .SingleOrDefaultAsync();

        if (route is null)
        {
            return null;
        }

        return new ManagedRoute(route.Id, route.Name, await WorkplacesOnAsync(routeId));
    }

    // Fråga 2 för båda metoderna ovanför: ruttens arbetsplatser, fartyg före terminaler och sedan i namnordning,
    // samma ordning som i ruttansvarigs lista över arbetsplatser.
    private async Task<IReadOnlyList<RouteWorkplace>> WorkplacesOnAsync(int routeId)
    {
        return await _db.Workplaces
            .Where(workplace => workplace.RouteId == routeId)
            .OrderBy(workplace => workplace.Type)
            .ThenBy(workplace => workplace.Name)
            .Select(workplace => new RouteWorkplace(workplace.Id, workplace.Name))
            .ToListAsync();
    }

    // Hämtar problemen som har loggats på ruttens arbetsplatser, öppna som stängda, äldst först.
    // Frågan byggs i steg, som sökningen i arkivet: de villkor som inte angavs läggs aldrig till.
    public async Task<IReadOnlyList<LoggedIssue>> GetLoggedOnRouteAsync(int routeId, int? workplaceId, DateTime? fromUtc)
    {
        // Grunden: problemen på ruttens arbetsplatser, med arbetsplatsens och kategorins namn.
        // Villkoret på rutten finns alltid med. Även om någon skickar in en arbetsplats på en annan rutt
        // ger frågan då inga rader. Det är en andra spärr utöver kontrollen i PatternService (MB-3).
        var query =
            from issue in _db.Issues
            join workplace in _db.Workplaces on issue.WorkplaceId equals workplace.Id
            join category in _db.Categories on issue.CategoryId equals category.Id
            where workplace.RouteId == routeId
            select new { issue, workplace, category };

        if (workplaceId is not null)
        {
            query = query.Where(row => row.workplace.Id == workplaceId);
        }

        if (fromUtc is not null)
        {
            query = query.Where(row => row.issue.CreatedAt >= fromUtc);
        }

        return await query
            // Äldst först. Id avgör ordningen om två problem har exakt samma tid.
            .OrderBy(row => row.issue.CreatedAt)
            .ThenBy(row => row.issue.Id)
            .Select(row => new LoggedIssue(row.workplace.Id, row.workplace.Name, row.category.Name, row.issue.Location))
            .ToListAsync();
    }
}
