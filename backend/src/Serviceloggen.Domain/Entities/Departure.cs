using System.Security.Cryptography;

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

    // Koden i adressen till avgångens publika sida, där passagerarna läser meddelanden utan att logga in (US-4.2).
    // Den är slumpad och inte avgångens id. Id-nummer går i ordning, så den som har sett avgång 12 hade kunnat
    // prova 11 och 13. En slumpad kod säger ingenting om de andra avgångarna (MB-4).
    public string PublicCode { get; private set; }

    // Kodens längd, och tecknen den får bestå av. Tecken som är lätta att blanda ihop när någon
    // läser av koden är borttagna: l, i och 1, samt o och 0.
    public const int PublicCodeLength = 8;
    public const string PublicCodeAlphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    // Skapar en ny avgång. Tiderna måste vara i UTC, och ankomsten måste ligga efter avgången.
    // Koden skickas in i stället för att slumpas här inne, så att ett test kan bestämma den.
    // Den som skapar en avgång tar en ny kod med Departure.NewPublicCode().
    public Departure(int routeId, int shipId, DateTime departsAt, DateTime arrivesAt, string publicCode)
    {
        if (!IsPublicCode(publicCode))
        {
            throw new ArgumentException(
                $"Den publika koden måste vara {PublicCodeLength} tecken ur {PublicCodeAlphabet}.", nameof(publicCode));
        }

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
        PublicCode = publicCode;
    }

    // Slumpar en ny publik kod. RandomNumberGenerator är operativsystemets slumpkälla för säkerhet.
    // Den vanliga Random duger inte här: dess tal går att räkna ut för den som har sett några av dem.
    // Åtta tecken ur 31 ger ungefär 850 miljarder möjliga koder, så en kod går inte att gissa sig till.
    // "static" betyder att metoden hör till klassen och anropas utan att en avgång finns: Departure.NewPublicCode().
    public static string NewPublicCode()
    {
        return RandomNumberGenerator.GetString(PublicCodeAlphabet, PublicCodeLength);
    }

    // Svarar på om avgången överlappar en tidsperiod, alltså om fartyget är ute på den här resan
    // någon gång mellan "from" och "to". Används när admin lägger in en ny avgång:
    // ett fartyg kan inte vara ute på två resor samtidigt.
    // En resa som börjar i samma ögonblick som en annan slutar överlappar inte. Det är samma gräns som i IsOngoingAt.
    public bool Overlaps(DateTime from, DateTime to)
    {
        return DepartsAt < to && from < ArrivesAt;
    }

    // Svarar på om en text ser ut som en publik kod: rätt längd och bara tillåtna tecken.
    // Konstruktorn använder den, och passagerarsidan använder den för att avvisa påhittade koder
    // utan att fråga databasen (MB-4). All är en metod som svarar på om villkoret gäller varje tecken.
    public static bool IsPublicCode(string? value)
    {
        return value is not null && value.Length == PublicCodeLength && value.All(PublicCodeAlphabet.Contains);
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
