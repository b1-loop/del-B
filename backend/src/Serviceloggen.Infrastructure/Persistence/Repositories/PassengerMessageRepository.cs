using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Messages;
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

    // Hämtar det passagerarsidan behöver om avgången med en viss publik kod: id, ruttens namn och avgångstiden.
    // Koden jämförs exakt. Kolumnen har ett unikt index, så frågan är snabb och ger högst en rad.
    public async Task<PublicDeparture?> GetPublicDepartureAsync(string publicCode)
    {
        // "join" kopplar ihop avgången med sin rutt, så att ruttens namn kan hämtas i samma fråga.
        return await (
            from departure in _db.Departures
            join route in _db.Routes on departure.RouteId equals route.Id
            where departure.PublicCode == publicCode
            select new PublicDeparture(departure.Id, route.Name, departure.DepartsAt))
            .SingleOrDefaultAsync();
    }

    // Hämtar alla meddelanden för en avgång. Här filtreras ingenting bort: vilka som visas avgör tjänsten.
    public async Task<IReadOnlyList<PassengerMessage>> GetByDepartureAsync(int departureId)
    {
        return await _db.PassengerMessages
            .AsNoTracking()
            .Where(message => message.DepartureId == departureId)
            .ToListAsync();
    }

    // Hämtar ett meddelande för att ändra det. Här används inte AsNoTracking:
    // EF Core ska hålla reda på meddelandet, så att ändringen kan sparas med SaveChangesAsync.
    public async Task<PassengerMessage?> GetByIdAsync(int messageId)
    {
        return await _db.PassengerMessages.SingleOrDefaultAsync(message => message.Id == messageId);
    }

    // Sparar ändringarna på de meddelanden som EF Core håller reda på.
    public async Task SaveChangesAsync()
    {
        await _db.SaveChangesAsync();
    }

    // Sparar ett nytt meddelande. När SaveChangesAsync är klar har databasen gett meddelandet dess id.
    public async Task AddAsync(PassengerMessage message)
    {
        _db.PassengerMessages.Add(message);
        await _db.SaveChangesAsync();
    }
}
