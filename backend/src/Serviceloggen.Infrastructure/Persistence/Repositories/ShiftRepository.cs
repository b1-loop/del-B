using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Shifts;

namespace Serviceloggen.Infrastructure.Persistence.Repositories;

// Läser skift ur databasen med EF Core. Uppfyller kontraktet IShiftRepository från Application.
public class ShiftRepository : IShiftRepository
{
    private readonly AppDbContext _db;

    public ShiftRepository(AppDbContext db)
    {
        _db = db;
    }

    // Hämtar skiftet som skiftledaren har vid tidpunkten, eller null om hen inte har något då.
    public async Task<OngoingShift?> GetOngoingForLeaderAsync(int shiftLeaderId, DateTime utcNow)
    {
        return await _db.Shifts
            // Skiftet pågår från och med starten fram till, men inte med, slutet. Det är samma regel som
            // Shift.IsOngoingAt. Den skrivs ut här eftersom databasen inte kan köra en C#-metod:
            // EF Core behöver villkoret i en form som går att översätta till SQL.
            .Where(shift => shift.ShiftLeaderId == shiftLeaderId
                && shift.StartsAt <= utcNow
                && utcNow < shift.EndsAt)
            // En skiftledare ska inte ha två skift samtidigt. Skulle datan ändå ha det väljs det som började först,
            // så att svaret blir detsamma varje gång.
            .OrderBy(shift => shift.StartsAt)
            .Select(shift => new OngoingShift(
                shift.Id,
                shift.WorkplaceId,
                shift.StartsAt,
                shift.EndsAt,
                // Skiftet är överlämnat om det finns en överlämning som utgår från det.
                // Any blir en "EXISTS" i SQL: databasen svarar ja eller nej utan att hämta överlämningen.
                _db.Handovers.Any(handover => handover.FromShiftId == shift.Id)))
            .FirstOrDefaultAsync();
    }
}
