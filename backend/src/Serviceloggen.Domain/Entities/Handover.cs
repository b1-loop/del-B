using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.Domain.Entities;

// En överlämning från ett skift till nästa. Den finns för att inget olöst problem
// ska försvinna vid skiftbytet (KF-7, US-2.1), och kvitteringen visar att
// informationen har kommit fram (US-2.2).
public class Handover
{
    // Längsta tillåtna kommentar. Används också för databasens kolumn och API:ts validering.
    public const int MaxCommentLength = 1000;

    // Texten när någon försöker kvittera en överlämning som redan är kvitterad.
    // Den är en konstant eftersom samma text används när databasen stoppar två kvitteringar i samma ögonblick.
    public const string AlreadyAcknowledged = "Överlämningen är redan kvitterad.";

    // Databasens nyckel.
    public int Id { get; private set; }

    // Skiftet som lämnar över.
    public int FromShiftId { get; private set; }

    // Skiftet som tar emot. Saknas om inget nästa skift är utsett (UC-3, felflöde 5a).
    public int? ToShiftId { get; private set; }

    // Skiftledaren som lämnade över.
    public int HandedOverById { get; private set; }

    // Kommentaren till nästa skift, t.ex. "Tekniker kommer 06:00".
    public string Comment { get; private set; }

    // När överlämningen gjordes, i UTC.
    public DateTime HandedOverAt { get; private set; }

    // Skiftledaren som kvitterade. Saknas tills överlämningen är kvitterad.
    public int? AcknowledgedById { get; private set; }

    // När överlämningen kvitterades, i UTC. Saknas tills den är kvitterad.
    public DateTime? AcknowledgedAt { get; private set; }

    // Sant när överlämningen är kvitterad. "=>" räknar ut svaret varje gång någon frågar,
    // så det kan aldrig hamna i otakt med AcknowledgedAt.
    public bool IsAcknowledged => AcknowledgedAt is not null;

    // Problemen som följde med, som en privat lista. Den fylls en gång, i konstruktorn.
    private readonly List<HandoverIssue> _issues = new();

    // Problemen så som andra får se dem: en skrivskyddad vy.
    // Listan är en ögonblicksbild av vad som var öppet vid skiftbytet och går inte att ändra efteråt.
    public IReadOnlyCollection<HandoverIssue> Issues => _issues.AsReadOnly();

    // En tom konstruktor som bara EF Core använder när en överlämning läses upp ur databasen.
    // Utan den skulle EF Core inte kunna skapa objektet, eftersom listan med problem inte är en kolumn.
    private Handover()
    {
        Comment = null!;
    }

    // Skapar en överlämning (US-2.1). Den är okvitterad från början.
    // openIssueIds är alla öppna problem på arbetsplatsen. Application hämtar dem,
    // så att den som lämnar över inte kan välja bort något.
    public Handover(
        int fromShiftId,
        int? toShiftId,
        int handedOverById,
        string comment,
        DateTime handedOverAt,
        IEnumerable<int> openIssueIds)
    {
        // Kommentaren krävs alltid, även när det inte finns några öppna problem.
        if (string.IsNullOrWhiteSpace(comment))
        {
            throw new DomainException("Skriv en kommentar till nästa skift.");
        }

        var trimmedComment = comment.Trim();

        // En övre gräns skyddar databasen mot orimligt långa texter.
        if (trimmedComment.Length > MaxCommentLength)
        {
            throw new DomainException($"Kommentaren får vara högst {MaxCommentLength} tecken.");
        }

        // Tiden måste vara i UTC, som alla andra tider i systemet.
        if (handedOverAt.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Tiden för överlämningen måste anges i UTC.", nameof(handedOverAt));
        }

        FromShiftId = fromShiftId;
        ToShiftId = toShiftId;
        HandedOverById = handedOverById;
        Comment = trimmedComment;
        HandedOverAt = handedOverAt;

        // Distinct tar bort dubbletter, så att samma problem inte kan stå två gånger i en överlämning.
        // En tom lista är tillåten: utan öppna problem räcker kommentaren (US-2.1, tredje kriteriet).
        foreach (var issueId in openIssueIds.Distinct())
        {
            _issues.Add(new HandoverIssue(issueId));
        }
    }

    // Kvitterar överlämningen: sparar vem som har läst den och när (US-2.2).
    // Att den som kvitterar är rätt mottagare kontrolleras i Application, innan anropet kommer hit.
    public void Acknowledge(int userId, DateTime at)
    {
        // Den första kvitteringen gäller. Annars kunde tiden skrivas över och mätvärdet bli fel.
        if (IsAcknowledged)
        {
            throw new DomainException(AlreadyAcknowledged);
        }

        // Kvitteringen ska visa att någon annan har tagit emot informationen.
        if (userId == HandedOverById)
        {
            throw new DomainException("Du kan inte kvittera din egen överlämning.");
        }

        // Tiden måste vara i UTC och kan inte ligga före själva överlämningen.
        if (at.Kind != DateTimeKind.Utc || at < HandedOverAt)
        {
            throw new ArgumentException("Tiden för kvitteringen måste vara i UTC och efter överlämningen.", nameof(at));
        }

        // Först nu, när alla kontroller har gått igenom, ändras överlämningen.
        AcknowledgedById = userId;
        AcknowledgedAt = at;
    }
}
