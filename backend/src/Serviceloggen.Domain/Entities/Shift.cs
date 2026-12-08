namespace Serviceloggen.Domain.Entities;

// Ett skift är en arbetsperiod på en arbetsplats med en ansvarig skiftledare.
// Överlämningen går från ett skift till nästa, så att inget olöst problem försvinner
// vid skiftbytet (KF-7, US-2.1).
public class Shift
{
    // Databasens nyckel.
    public int Id { get; private set; }

    // Arbetsplatsen som skiftet bemannar.
    public int WorkplaceId { get; private set; }

    // Skiftledaren som ansvarar för skiftet. Bara hen får lämna över det.
    public int ShiftLeaderId { get; private set; }

    // När skiftet börjar, i UTC.
    public DateTime StartsAt { get; private set; }

    // När skiftet slutar, i UTC.
    public DateTime EndsAt { get; private set; }

    // Skapar ett nytt skift. Tiderna måste vara i UTC, och slutet måste ligga efter starten.
    public Shift(int workplaceId, int shiftLeaderId, DateTime startsAt, DateTime endsAt)
    {
        // Vi kräver UTC, så att lokal tid aldrig råkar sparas.
        if (startsAt.Kind != DateTimeKind.Utc || endsAt.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Tiderna för ett skift måste anges i UTC.");
        }

        // Ett skift som slutar innan det börjar, eller i samma ögonblick, är ett fel i datan.
        if (endsAt <= startsAt)
        {
            throw new ArgumentException("Skiftets sluttid måste ligga efter starttiden.", nameof(endsAt));
        }

        WorkplaceId = workplaceId;
        ShiftLeaderId = shiftLeaderId;
        StartsAt = startsAt;
        EndsAt = endsAt;
    }

    // Svarar på om skiftet pågår vid en viss tidpunkt.
    // Tidpunkten skickas in, så att metoden går att testa utan att bero på datorns klocka.
    public bool IsOngoingAt(DateTime utcNow)
    {
        // Skiftet pågår från och med starten fram till, men inte med, slutet.
        // Därför pågår aldrig två skift som avlöser varandra samtidigt.
        return StartsAt <= utcNow && utcNow < EndsAt;
    }
}
