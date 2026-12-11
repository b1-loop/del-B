using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.Domain.Entities;

// Ett kort meddelande från skiftledaren till passagerarna på en avgång, t.ex. "Restaurangen stänger 21:00 ikväll."
// (US-4.1, KF-8). Det visas på avgångens publika sida tills tiden har gått ut eller tills det tas bort.
// Entiteten ligger i Domain, eftersom reglerna för vad ett meddelande får innehålla hör till verksamheten:
// de ska gälla oavsett om meddelandet kommer från appen, från ett direkt anrop eller från testdatan.
public class PassengerMessage
{
    // Längsta tillåtna text. Kunden ändrade gränsen från 160 till 200 tecken (KF-8).
    public const int MaxTextLength = 200;

    // Felmeddelandena är publika, så att testerna kan jämföra mot samma text som användaren ser.
    public const string TextRequired = "Skriv ett meddelande.";
    public const string VisibleUntilMustBeLater = "Tiden som meddelandet visas till måste ligga framåt i tiden.";
    public static readonly string TextTooLong = $"Meddelandet får vara högst {MaxTextLength} tecken.";

    // Databasens nyckel.
    public int Id { get; private set; }

    // Avgången som meddelandet gäller. Passagerarna på en annan avgång ser det inte.
    public int DepartureId { get; private set; }

    // Skiftledaren som skickade meddelandet. Namnet visas aldrig för passagerarna (MB-4),
    // men det ska gå att se i efterhand vem som skrev vad.
    public int CreatedById { get; private set; }

    // Själva texten, utan blanktecken i början och slutet.
    public string Text { get; private set; }

    // När meddelandet skickades, i UTC.
    public DateTime CreatedAt { get; private set; }

    // Hur länge meddelandet visas, i UTC. Från och med den här tidpunkten visas det inte längre (US-4.2).
    public DateTime VisibleUntil { get; private set; }

    // Sant om skiftledaren har tagit bort meddelandet (US-4.3). Raden finns kvar i databasen, men visas inte.
    // Så blir det spårbart vad som har stått på den publika sidan, och ingenting raderas.
    public bool Removed { get; private set; }

    // Skapar ett meddelande. Kastar DomainException om texten saknas eller är för lång (US-4.1, andra kriteriet,
    // och MB-5), eller om tiden det ska visas till inte ligger efter tiden det skickades.
    public PassengerMessage(int departureId, int createdById, string text, DateTime createdAt, DateTime visibleUntil)
    {
        // Ett meddelande utan text säger ingenting. Bara blanktecken räknas som tomt.
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new DomainException(TextRequired);
        }

        var trimmedText = text.Trim();

        // Längden mäts efter att blanktecken i kanterna har tagits bort, så att de inte äter av de 200 tecknen.
        if (trimmedText.Length > MaxTextLength)
        {
            throw new DomainException(TextTooLong);
        }

        // Tiderna måste vara i UTC, som alla andra tider i systemet. Det är ett fel i koden, inte hos användaren,
        // och därför ett ArgumentException och inte ett DomainException.
        if (createdAt.Kind != DateTimeKind.Utc || visibleUntil.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Tiderna för ett meddelande måste anges i UTC.");
        }

        // Ett meddelande som redan har gått ut när det skickas skulle aldrig synas för någon.
        if (visibleUntil <= createdAt)
        {
            throw new DomainException(VisibleUntilMustBeLater);
        }

        DepartureId = departureId;
        CreatedById = createdById;
        Text = trimmedText;
        CreatedAt = createdAt;
        VisibleUntil = visibleUntil;
    }

    // Svarar på om meddelandet ska visas för passagerarna vid en viss tidpunkt (US-4.2).
    // Tidpunkten skickas in i stället för att läsas från datorns klocka, så att metoden går att testa.
    public bool IsVisibleAt(DateTime utcNow)
    {
        // Ett borttaget meddelande visas aldrig. Annars visas det fram till, men inte med, tiden det gäller till.
        return !Removed && utcNow < VisibleUntil;
    }

    // Tar bort meddelandet från passagerarsidan (US-4.3). Raden finns kvar i databasen:
    // den märks bara som borttagen, och IsVisibleAt svarar sedan alltid nej.
    // Att ta bort ett meddelande som redan är borttaget ändrar ingenting och är inget fel.
    // Det finns ingen metod för att ångra. Stämmer informationen igen skickas ett nytt meddelande.
    public void Remove()
    {
        Removed = true;
    }
}
