using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Repositories;

// Sparar och läser överlämningar med EF Core. Uppfyller kontraktet IHandoverRepository från Application.
public class HandoverRepository : IHandoverRepository
{
    private readonly AppDbContext _db;

    public HandoverRepository(AppDbContext db)
    {
        _db = db;
    }

    // AnyAsync frågar bara "finns det någon rad?" och hämtar ingen data.
    public async Task<bool> ExistsForShiftAsync(int shiftId)
    {
        return await _db.Handovers.AnyAsync(handover => handover.FromShiftId == shiftId);
    }

    // Sparar en ny överlämning (US-2.1).
    public async Task AddAsync(Handover handover)
    {
        // Add lägger överlämningen i kön av ändringar. Raderna i kopplingstabellen, en per problem som följde med,
        // hänger på överlämningen och följer med av sig själva.
        _db.Handovers.Add(handover);

        // Allt sparas i en transaktion: överlämningen och hela listan med problem, eller ingenting.
        // En halv överlämning, där några problem saknas, kan alltså inte uppstå.
        await _db.SaveChangesAsync();
    }
}
