namespace Serviceloggen.Domain.Entities;

// En avgång är en resa med ett bestämt fartyg, från avgångstid till ankomsttid.
// Ett problem som loggas ombord sparar avgången där det upptäcktes (US-1.1).
// Problemet hör ändå till fartyget och följer med till nästa avgång tills det stängs.
public class Departure
{
    // Databasens nyckel.
    public int Id { get; private set; }

    // Rutten som avgången går på.
    public int RouteId { get; private set; }

    // Fartyget som kör avgången. Numret pekar på en Workplace av typen Ship.
    public int ShipId { get; private set; }

    // När fartyget avgår, i UTC (världens gemensamma klocka, utan sommartid).
    public DateTime DepartsAt { get; private set; }

    // När fartyget kommer fram, i UTC.
    public DateTime ArrivesAt { get; private set; }

    // Skapar en ny avgång. Tiderna måste vara i UTC, och ankomsten måste ligga efter avgången.
    public Departure(int routeId, int shipId, DateTime departsAt, DateTime arrivesAt)
    {
        // Kind talar om vilken sorts tid det är. Vi kräver UTC, så att lokal tid aldrig råkar sparas.
        if (departsAt.Kind != DateTimeKind.Utc || arrivesAt.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Tiderna för en avgång måste anges i UTC.");
        }

        // En resa som slutar innan den börjar, eller i samma ögonblick, är ett fel i datan.
        if (arrivesAt <= departsAt)
        {
            throw new ArgumentException("Ankomsttiden måste ligga efter avgångstiden.", nameof(arrivesAt));
        }

        RouteId = routeId;
        ShipId = shipId;
        DepartsAt = departsAt;
        ArrivesAt = arrivesAt;
    }

    // Svarar på om avgången pågår vid en viss tidpunkt.
    // Tidpunkten skickas in i stället för att läsas från datorns klocka,
    // så att metoden ger samma svar varje gång i ett test.
    public bool IsOngoingAt(DateTime utcNow)
    {
        // Avgången pågår från och med avgångstiden fram till, men inte med, ankomsttiden.
        return DepartsAt <= utcNow && utcNow < ArrivesAt;
    }
}
