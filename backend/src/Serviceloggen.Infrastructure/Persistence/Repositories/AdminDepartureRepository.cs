using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Admin;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Infrastructure.Persistence.Repositories;

// Admin-delens frågor om fartyg och avgångar, med EF Core. Uppfyller kontraktet IAdminDepartureRepository.
// Här finns inga regler. Vem som får, och vilka avgångar som går att lägga in, avgörs i AdminDepartureService.
public class AdminDepartureRepository : IAdminDepartureRepository
{
    private readonly AppDbContext _db;

    public AdminDepartureRepository(AppDbContext db)
    {
        _db = db;
    }

    // Alla fartyg med sin rutt, i namnordning.
    public async Task<IReadOnlyList<AdminShip>> GetShipsAsync()
    {
        return await Ships(onlyWorkplaceId: null).ToListAsync();
    }

    // Ett fartyg. En terminal och en arbetsplats som inte finns ger båda null,
    // eftersom frågan bara letar bland arbetsplatser av typen fartyg.
    public async Task<AdminShip?> GetShipAsync(int workplaceId)
    {
        return await Ships(onlyWorkplaceId: workplaceId).SingleOrDefaultAsync();
    }

    // Fartygets pågående och kommande avgångar. De behövs för att se om en ny avgång krockar med någon av dem.
    public async Task<IReadOnlyList<Departure>> GetByShipEndingAfterAsync(int shipId, DateTime utc)
    {
        return await _db.Departures
            .AsNoTracking()
            .Where(departure => departure.ShipId == shipId && departure.ArrivesAt > utc)
            .ToListAsync();
    }

    // Alla fartygs pågående och kommande avgångar, tidigast först, med fartygets och ruttens namn.
    public async Task<IReadOnlyList<AdminDeparture>> GetEndingAfterAsync(DateTime utc)
    {
        return await (
            from departure in _db.Departures
            join ship in _db.Workplaces on departure.ShipId equals ship.Id
            join route in _db.Routes on departure.RouteId equals route.Id
            where departure.ArrivesAt > utc
            orderby departure.DepartsAt, departure.Id
            select new AdminDeparture(departure.Id, ship.Name, route.Name, departure.DepartsAt, departure.ArrivesAt, departure.PublicCode))
            .ToListAsync();
    }

    // Sparar en ny avgång. När SaveChangesAsync är klar har databasen gett avgången dess id.
    public async Task AddAsync(Departure departure)
    {
        _db.Departures.Add(departure);
        await _db.SaveChangesAsync();
    }

    // Grundfrågan som de två första metoderna delar: arbetsplatser av typen fartyg, ihopkopplade med sin rutt,
    // i namnordning. Med ett id blir det bara den arbetsplatsen.
    // IQueryable betyder att frågan inte har körts än. Den skickas först när den som anropar ber om svaret.
    // Villkoren och sorteringen står före "select new AdminShip(...)" med flit. När läsmodellen väl är byggd
    // vet databasen inte längre vilken kolumn som hamnade i vilket fält, och då går det inte att filtrera på den.
    private IQueryable<AdminShip> Ships(int? onlyWorkplaceId)
    {
        return
            from workplace in _db.Workplaces
            join route in _db.Routes on workplace.RouteId equals route.Id
            where workplace.Type == WorkplaceType.Ship
            where onlyWorkplaceId == null || workplace.Id == onlyWorkplaceId
            orderby workplace.Name
            select new AdminShip(workplace.Id, workplace.Name, route.Id, route.Name);
    }
}