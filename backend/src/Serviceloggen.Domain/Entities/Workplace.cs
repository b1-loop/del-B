using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Domain.Entities;

// En arbetsplats är ett fartyg eller en terminal.
// Problem, skift och användare kopplas till en arbetsplats, och behörigheten bygger på den:
// man ser bara problemen på sin egen arbetsplats (KF-3, US-5.2).
public class Workplace
{
    // Databasens nyckel. Den sätts av databasen när arbetsplatsen sparas första gången.
    // "private set" betyder att bara klassen själv (och EF Core) kan ändra värdet.
    public int Id { get; private set; }

    // Vilken rutt arbetsplatsen hör till. Ruttansvarig ser alla arbetsplatser på sina rutter.
    public int RouteId { get; private set; }

    // Fartyg eller terminal.
    public WorkplaceType Type { get; private set; }

    // Namnet som visas överst i appen, t.ex. "M/S Nordvåg" eller "Terminal Göteborg".
    public string Name { get; private set; }

    // Skapar en ny arbetsplats. Konstruktorn är enda vägen in,
    // så en arbetsplats utan namn kan aldrig finnas.
    public Workplace(int routeId, WorkplaceType type, string name)
    {
        // Kastar ett fel om namnet saknas eller bara består av mellanslag.
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        RouteId = routeId;
        Type = type;
        // Trim tar bort mellanslag i början och slutet, så att " M/S Nordvåg " sparas som "M/S Nordvåg".
        Name = name.Trim();
    }
}
