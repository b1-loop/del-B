using Microsoft.EntityFrameworkCore;
using Npgsql;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Handovers;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Exceptions;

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

        try
        {
            // Allt sparas i en transaktion: överlämningen och hela listan med problem, eller ingenting.
            // En halv överlämning, där några problem saknas, kan alltså inte uppstå.
            await _db.SaveChangesAsync();
        }
        // Två anrop för samma skift i exakt samma ögonblick hinner båda förbi kontrollen i HandoverService,
        // eftersom ingen av överlämningarna är sparad när den andra frågar. Då är det databasens unika index
        // på FromShiftId som stoppar den andra. PostgreSQL svarar med felkoden 23505 ("unique violation").
        // "when" gör att bara just det felet fångas. Alla andra databasfel går vidare som vanligt och blir 500.
        // Felet görs om till samma DomainException som kontrollen ger, så att svaret blir 400 med en begriplig text.
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new DomainException(HandoverService.AlreadyHandedOver);
        }
    }

    // Frågan skrivs i nästa steg. Tills dess kastar metoden ett fel, så att ingen kan tro att den fungerar.
    public Task<IReadOnlyList<HandoverDetails>> GetPendingForAsync(int userId, int? workplaceId)
    {
        throw new NotImplementedException();
    }
}
