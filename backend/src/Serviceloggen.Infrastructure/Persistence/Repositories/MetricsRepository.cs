using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Metrics;

namespace Serviceloggen.Infrastructure.Persistence.Repositories;

// Hämtar det som mätvärdena behöver ur databasen med EF Core. Uppfyller kontraktet IMetricsRepository från Application.
// Här räknas ingenting. Frågorna lämnar rader med två uppgifter var, och MetricsCalculator räknar.
// Det frågorna däremot avgör är vilka rader som hör till rutten.
public class MetricsRepository : IMetricsRepository
{
    private readonly AppDbContext _db;

    public MetricsRepository(AppDbContext db)
    {
        _db = db;
    }

    // Hämtar alla problem som har loggats på ruttens arbetsplatser, öppna som stängda, äldst först.
    public async Task<IReadOnlyList<MeasuredIssue>> GetIssuesOnRouteAsync(int routeId)
    {
        // Ett problem hör till en arbetsplats, och arbetsplatsen hör till en rutt.
        // "join" kopplar ihop de två tabellerna, så att villkoret kan ställas på rutten.
        return await (
            from issue in _db.Issues
            join workplace in _db.Workplaces on issue.WorkplaceId equals workplace.Id
            where workplace.RouteId == routeId
            orderby issue.CreatedAt, issue.Id
            // Bara de två kolumner som uträkningen behöver hämtas, inte hela problemet.
            select new MeasuredIssue(issue.CreatedAt, issue.IsRecurring))
            .ToListAsync();
    }

    // Hämtar alla överlämningar från skift på ruttens arbetsplatser, kvitterade som okvitterade, äldst först.
    public async Task<IReadOnlyList<MeasuredHandover>> GetHandoversOnRouteAsync(int routeId)
    {
        // En överlämning har ingen egen koppling till en rutt. Vägen dit går i tre led:
        // överlämningen → skiftet den lämnades från → skiftets arbetsplats → arbetsplatsens rutt.
        return await (
            from handover in _db.Handovers
            join shift in _db.Shifts on handover.FromShiftId equals shift.Id
            join workplace in _db.Workplaces on shift.WorkplaceId equals workplace.Id
            where workplace.RouteId == routeId
            orderby handover.HandedOverAt, handover.Id
            select new MeasuredHandover(handover.HandedOverAt, handover.AcknowledgedAt))
            .ToListAsync();
    }
}
