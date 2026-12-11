using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.Application.Admin;

// Användningsfallet "admin lägger in avgångar" (#49, behörighetsmatrisen i Del A).
// Tjänsten avgör vem som får, och kontrollerar att avgången går att lägga in.
// Admin får bara det som står här: se fartyg och avgångar och lägga in nya. Inga problem, inga meddelanden (beslut 27).
public class AdminDepartureService
{
    public const string OnlyAdmin = "Bara admin får lägga in avgångar.";
    public const string ShipRequired = "Välj ett fartyg.";
    public const string TimesRequired = "Ange både avgångstid och ankomsttid.";
    public const string TimesNeedTimeZone = "Tiderna måste anges i UTC eller med tidszon.";
    public const string ArrivalMustBeLater = "Ankomsttiden måste ligga efter avgångstiden.";
    public const string DepartureMustBeInTheFuture = "Avgångstiden måste ligga framåt i tiden.";
    public const string Overlapping = "Fartyget har redan en avgång under den tiden.";

    private readonly IAdminDepartureRepository _departures;

    public AdminDepartureService(IAdminDepartureRepository departures)
    {
        _departures = departures;
    }

    // Fartygen som admin kan välja bland i formuläret.
    public async Task<IReadOnlyList<AdminShip>> GetShipsAsync(CurrentUser user)
    {
        RequireAdmin(user);

        return await _departures.GetShipsAsync();
    }

    // Alla fartygs pågående och kommande avgångar, så att admin ser vad som redan är inlagt.
    public async Task<IReadOnlyList<AdminDeparture>> GetCurrentAndUpcomingAsync(CurrentUser user, DateTime utcNow)
    {
        RequireAdmin(user);

        return await _departures.GetEndingAfterAsync(utcNow);
    }

    // Lägger in en ny avgång och svarar med den, så som listan visar den.
    // Ordningen är densamma som i de andra tjänsterna: först behörighet, sedan reglerna, sist sparas något.
    public async Task<AdminDeparture> CreateAsync(CurrentUser user, CreateDepartureRequest request, DateTime utcNow)
    {
        // 1. Bara admin (behörighetsmatrisen). Rollen står i token.
        RequireAdmin(user);

        // 2. Är allt ifyllt?
        if (request.ShipId is null)
        {
            throw new DomainException(ShipRequired);
        }

        if (request.DepartsAt is null || request.ArrivesAt is null)
        {
            throw new DomainException(TimesRequired);
        }

        // 3. Tiderna görs om till UTC. En tid utan tidszon går inte att tolka säkert:
        //    "08:00" i Göteborg och "08:00" i UTC är två olika tidpunkter.
        var departsAt = ToUtc(request.DepartsAt.Value);
        var arrivesAt = ToUtc(request.ArrivesAt.Value);

        if (arrivesAt <= departsAt)
        {
            throw new DomainException(ArrivalMustBeLater);
        }

        // 4. En avgång som redan har gått läggs inte in. Historiken ska inte kunna skrivas i efterhand.
        if (departsAt <= utcNow)
        {
            throw new DomainException(DepartureMustBeInTheFuture);
        }

        // 5. Arbetsplatsen måste finnas och vara ett fartyg. En terminal har inga avgångar.
        var ship = await _departures.GetShipAsync(request.ShipId.Value);
        if (ship is null)
        {
            throw new DomainException(ShipRequired);
        }

        // 6. Ett fartyg kan inte vara ute på två resor samtidigt. Startsidan visar "den avgång som pågår",
        //    och med två som överlappar hade den inte vetat vilken. Frågan ställs till entiteten, som äger regeln.
        var existing = await _departures.GetByShipEndingAfterAsync(ship.Id, departsAt);
        if (existing.Any(departure => departure.Overlaps(departsAt, arrivesAt)))
        {
            throw new ConflictException(Overlapping);
        }

        // 7. Skapa avgången. Rutten följer av fartyget, och koden till passagerarsidan slumpas här.
        var created = new Departure(ship.RouteId, ship.Id, departsAt, arrivesAt, Departure.NewPublicCode());

        // Först här sparas något.
        await _departures.AddAsync(created);

        return new AdminDeparture(created.Id, ship.Name, ship.RouteName, created.DepartsAt, created.ArrivesAt, created.PublicCode);
    }

    // Kastar ForbiddenException för alla andra roller än admin.
    private static void RequireAdmin(CurrentUser user)
    {
        if (user.Role != UserRole.Admin)
        {
            throw new ForbiddenException(OnlyAdmin);
        }
    }

    // Gör om en tid till UTC. Kind talar om vilken sorts tid det är: UTC, lokal tid eller okänt.
    // En tid som kom med "Z" är redan UTC. En tid med tidszon, t.ex. "+01:00", har gjorts om till lokal tid
    // när anropet lästes in och räknas om här. En tid utan någon uppgift nekas.
    private static DateTime ToUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => throw new DomainException(TimesNeedTimeZone)
        };
    }
}