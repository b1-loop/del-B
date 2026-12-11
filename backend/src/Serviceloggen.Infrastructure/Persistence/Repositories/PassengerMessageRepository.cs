using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Repositories;

// Läser avgångar och sparar meddelanden till passagerarna med EF Core.
// Uppfyller kontraktet IPassengerMessageRepository från Application.
// Här finns inga regler. Vem som får skicka och vad ett meddelande får innehålla avgörs
// i PassengerMessageService och i entiteten PassengerMessage, innan något når hit.
public class PassengerMessageRepository : IPassengerMessageRepository
{
    private readonly AppDbContext _db;

    public PassengerMessageRepository(AppDbContext db)
    {
        _db = db;
    }

    // Hämtar en avgång med dess id. Svarar null om den inte finns.
    // AsNoTracking säger att avgången bara ska läsas: EF Core behöver inte hålla reda på den för att kunna spara ändringar.
    public async Task<Departure?> GetDepartureAsync(int departureId)
    {
        return await _db.Departures
            .AsNoTracking()
            .SingleOrDefaultAsync(departure => departure.Id == departureId);
    }

    // Sparar ett nytt meddelande. När SaveChangesAsync är klar har databasen gett meddelandet dess id.
    public async Task AddAsync(PassengerMessage message)
    {
        _db.PassengerMessages.Add(message);
        await _db.SaveChangesAsync();
    }
}
