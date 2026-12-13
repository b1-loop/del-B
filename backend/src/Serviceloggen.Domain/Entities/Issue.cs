using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.Domain.Entities;

// Ett problem som personalen har loggat, t.ex. ett trasigt lås i hytt 7312.
// Problemet hör till en arbetsplats (fartyg eller terminal), inte till en avgång (KF-3),
// och det raderas aldrig (KF-4).
public class Issue
{
    // Längsta tillåtna texter. De används också när databasens kolumner och API:ts validering sätts upp.
    // "public const" gör att andra lager kan läsa värdena utan att kunna ändra dem.
    public const int MaxLocationLength = 100;
    public const int MaxDescriptionLength = 1000;
    public const int MaxCommentLength = 1000;

    // Databasens nyckel.
    public int Id { get; private set; }

    // Arbetsplatsen där problemet finns. Avgör vem som får se det (US-5.2).
    public int WorkplaceId { get; private set; }

    // Avgången där problemet upptäcktes. Saknas för problem i terminalen (US-1.7).
    public int? DepartureId { get; private set; }

    // Kategorin, t.ex. Hytt eller Skyltning.
    public int CategoryId { get; private set; }

    // Användaren som loggade problemet.
    public int CreatedById { get; private set; }

    // Var problemet finns, som fritext, t.ex. "Hytt 7312".
    public string Location { get; private set; }

    // En kort beskrivning av vad som är fel.
    public string Description { get; private set; }

    // Hur allvarligt problemet är: Låg, Medel eller Hög (S3). Den som loggar måste välja,
    // och problem med Hög visas överst i listan (US-1.4, S8).
    public IssueSeverity Severity { get; private set; }

    // Läget just nu. Ett nytt problem är alltid öppet.
    public IssueStatus Status { get; private set; }

    // När problemet loggades, i UTC.
    public DateTime CreatedAt { get; private set; }

    // Skiftledaren som stängde problemet. Saknas så länge problemet är öppet.
    public int? ClosedById { get; private set; }

    // När problemet stängdes, i UTC. Saknas så länge problemet är öppet.
    // Ett stängt problem är arkiverat: det syns inte bland de öppna men finns kvar (KF-4).
    public DateTime? ClosedAt { get; private set; }

    // Sant om samma kategori och plats har loggats tidigare inom 30 dagar (KF-6).
    // Återkommande problem visas först i listan (US-1.4) och räknas i mätvärde 1.
    // Ett nytt problem är inte återkommande förrän någon har sagt det med MarkAsRecurring().
    public bool IsRecurring { get; private set; }

    // Problemets versionsnummer. Det börjar på 1 och ökas med ett varje gång problemet ändras,
    // alltså vid varje kommentar och när det stängs.
    // Numret används för att upptäcka att någon annan har ändrat problemet under tiden (US-1.6, fjärde kriteriet):
    // den som stänger skickar med versionen hen såg, och stämmer den inte längre nekas stängningen.
    public int Version { get; private set; }

    // Historiken som en privat lista. Bara klassens egna metoder kan lägga till i den.
    private readonly List<IssueEvent> _events = new();

    // Historiken så som andra får se den: en skrivskyddad vy.
    // Den som läser kan gå igenom händelserna men inte lägga till, ändra eller ta bort (MB-2).
    public IReadOnlyCollection<IssueEvent> Events => _events.AsReadOnly();

    // En tom konstruktor som bara EF Core använder när ett problem läses upp ur databasen.
    // Utan den skulle EF Core köra konstruktorn nedanför och lägga till en ny "Skapad"-händelse vid varje läsning.
    // "null!" betyder "värdet sätts strax": EF Core fyller i texterna från databasen direkt efteråt.
    private Issue()
    {
        Location = null!;
        Description = null!;
    }

    // Loggar ett nytt problem (US-1.1). Statusen är ingen parameter:
    // den som loggar kan inte välja något annat än Öppen.
    public Issue(
        int workplaceId,
        int? departureId,
        int categoryId,
        int createdById,
        string location,
        string description,
        IssueSeverity severity,
        DateTime createdAt)
    {
        // Platsen och beskrivningen kontrolleras och rensas på mellanslag i kanterna.
        Location = RequireText(location, "Plats", MaxLocationLength);
        Description = RequireText(description, "Beskrivning", MaxDescriptionLength);

        Severity = RequireSeverity(severity);

        // Tiden måste vara i UTC, så att lokal tid aldrig sparas av misstag.
        if (createdAt.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Tiden då problemet loggades måste anges i UTC.", nameof(createdAt));
        }

        WorkplaceId = workplaceId;
        DepartureId = departureId;
        CategoryId = categoryId;
        CreatedById = createdById;
        CreatedAt = createdAt;
        Status = IssueStatus.Open;

        // Ett nytt problem har version 1.
        Version = 1;

        // Historiken börjar med händelsen "Skapad", så att det syns vem som loggade och när.
        _events.Add(new IssueEvent(createdById, IssueEventType.Created, IssueStatus.Open, comment: null, createdAt));
    }

    // Markerar problemet som återkommande (KF-6).
    // Om det är återkommande avgörs utanför den här klassen, eftersom det kräver en sökning
    // bland tidigare problem i databasen, och domänen känner inte till någon databas.
    public void MarkAsRecurring()
    {
        IsRecurring = true;
    }

    // Tar bort markeringen. Den används bara när kategorin eller platsen har rättats (US-1.8, tredje kriteriet):
    // då gällde markeringen en plats som problemet aldrig hörde till. I övrigt tas en markering aldrig bort,
    // eftersom det inte slutar vara sant att felet har funnits förut.
    public void UnmarkAsRecurring()
    {
        IsRecurring = false;
    }

    // Så många dagar bakåt som räknas när vi avgör om ett problem är återkommande (KF-6).
    public const int RecurrenceWindowDays = 30;

    // Gör om en plats till en standardform, så att två sätt att skriva samma plats kan jämföras (KF-6).
    // "Hytt 7312", "hytt  7312" och " HYTT 7312 " blir alla "hytt 7312".
    // Metoden är "static": den hör till klassen och inte till ett enskilt problem, så den går att anropa
    // med vilken text som helst, även innan något problem finns.
    // Det som sparas och visas är fortfarande platsen så som användaren skrev den. Standardformen används bara vid jämförelse.
    public static string NormalizeLocation(string location)
    {
        // Split utan angivet skiljetecken delar texten vid alla sorters tomrum (mellanslag, tabbar, radbrytningar).
        // RemoveEmptyEntries slänger de tomma bitar som uppstår när flera mellanslag står i rad eller i kanterna.
        var words = location.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        // Orden sätts ihop igen med exakt ett mellanslag emellan, och görs om till små bokstäver.
        // ToLowerInvariant ger samma resultat oavsett vilket språk servern är inställd på, även för Å, Ä och Ö.
        return string.Join(' ', words).ToLowerInvariant();
    }

    // Sant om det här problemet finns på samma plats som den angivna texten, efter att båda har gjorts om till standardform.
    public bool IsAtSameLocationAs(string otherLocation)
    {
        return NormalizeLocation(Location) == NormalizeLocation(otherLocation);
    }

    // Lägger till en kommentar i historiken, t.ex. "tekniker kallad" (US-1.5).
    // Kommentaren ändrar inte statusen. Den visar bara vad som har gjorts hittills.
    public void AddComment(int userId, string comment, DateTime at)
    {
        // Ett stängt problem är arkiverat. Kommer felet tillbaka loggas ett nytt problem i stället.
        if (Status != IssueStatus.Open)
        {
            throw new DomainException("Problemet är stängt och kan inte kommenteras.");
        }

        // En tom kommentar sparas inte (US-1.5, andra kriteriet).
        var trimmedComment = RequireText(comment, "Kommentar", MaxCommentLength);

        // Tiden måste vara i UTC, som alla andra tider i systemet.
        if (at.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Tiden för kommentaren måste anges i UTC.", nameof(at));
        }

        // toStatus är null eftersom en kommentar inte byter status.
        _events.Add(new IssueEvent(userId, IssueEventType.Comment, toStatus: null, trimmedComment, at));

        // Problemet har ändrats, så det får en ny version. Raden står sist: nekas kommentaren ovanför
        // har metoden redan avbrutits, och då är versionen densamma som förut.
        Version++;
    }

    // Rättar kategori, plats, svårighetsgrad och beskrivning på ett öppet problem (US-1.8).
    // Det som stod förut sparas i historiken, så att en rättning aldrig tar bort något (MB-7).
    // Metoden svarar true om något ändrades, och false om allt redan stod som det skulle.
    // Vem som får rätta (den som loggade, under samma skift, eller skiftledaren) kontrolleras
    // i Application innan anropet kommer hit, eftersom det kräver uppslag i databasen.
    public bool Correct(int userId, int categoryId, string location, string description, IssueSeverity severity, DateTime at)
    {
        // Ett stängt problem ligger i arkivet och kan inte rättas av någon, inte heller av skiftledaren.
        if (Status != IssueStatus.Open)
        {
            throw new DomainException("Problemet är stängt och kan inte rättas.");
        }

        // Samma regler som när problemet loggades: inget fält får tömmas (US-1.8, fjärde kriteriet).
        var newLocation = RequireText(location, "Plats", MaxLocationLength);
        var newDescription = RequireText(description, "Beskrivning", MaxDescriptionLength);
        var newSeverity = RequireSeverity(severity);

        if (at.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Tiden för rättningen måste anges i UTC.", nameof(at));
        }

        // Vilka fält ändrades? Jämförelsen görs efter att texterna har rensats,
        // så att ett extra mellanslag i slutet inte räknas som en ändring.
        var categoryChanged = categoryId != CategoryId;
        var locationChanged = newLocation != Location;
        var severityChanged = newSeverity != Severity;
        var descriptionChanged = newDescription != Description;

        // Ändrades ingenting sparas ingenting, och historiken får ingen tom rad (UC-9, flöde 4a).
        if (!categoryChanged && !locationChanged && !severityChanged && !descriptionChanged)
        {
            return false;
        }

        // Händelsen skapas före ändringen, medan de gamla värdena fortfarande står kvar.
        // "villkor ? a : b" betyder "a om villkoret är sant, annars b". Ett fält som inte ändrades får null.
        _events.Add(IssueEvent.Correction(
            userId,
            at,
            categoryChanged ? CategoryId : null,
            locationChanged ? Location : null,
            severityChanged ? Severity : null,
            descriptionChanged ? Description : null));

        CategoryId = categoryId;
        Location = newLocation;
        Severity = newSeverity;
        Description = newDescription;

        // Ny version, så att någon som tittar på den gamla bilden inte kan stänga eller rätta ovanpå (UC-9, flöde 4c).
        Version++;
        return true;
    }

    // Stänger problemet och sparar vad som gjordes (US-1.6, KF-5).
    // Att den som stänger är skiftledare kontrolleras i API:t, innan anropet kommer hit (MB-1).
    public void Close(int userId, IssueStatus toStatus, string comment, DateTime at)
    {
        // Ett problem kan bara stängas en gång. Efter det är det arkiverat.
        if (Status != IssueStatus.Open)
        {
            throw new DomainException("Problemet är redan stängt.");
        }

        // Det finns två sätt att stänga. "Öppen" är inte ett av dem.
        if (toStatus is not (IssueStatus.Resolved or IssueStatus.CannotBeResolvedOnBoard))
        {
            throw new DomainException("Ett problem stängs som Åtgärdad eller Kan inte åtgärdas ombord.");
        }

        // Kommentaren krävs, så att nästa person som ser samma fel vet vad som har provats (KF-5).
        if (string.IsNullOrWhiteSpace(comment))
        {
            throw new DomainException("Skriv vad som gjordes innan problemet stängs.");
        }

        // Här finns texten säkert. RequireText rensar mellanslag och kontrollerar längden.
        var trimmedComment = RequireText(comment, "Kommentar", MaxCommentLength);

        // Tiden måste vara i UTC, som alla andra tider i systemet.
        if (at.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Tiden för stängningen måste anges i UTC.", nameof(at));
        }

        // Först nu, när alla kontroller har gått igenom, ändras problemet.
        Status = toStatus;
        ClosedById = userId;
        ClosedAt = at;
        _events.Add(new IssueEvent(userId, IssueEventType.Closed, toStatus, trimmedComment, at));
        Version++;
    }

    // Hjälpmetod som kontrollerar svårighetsgraden. Den används både när ett problem loggas och när det rättas.
    // Enum.IsDefined svarar nej på 0, som är vad som kommer in när ingen nivå har valts,
    // och på tal som 7 som inte är någon nivå.
    private static IssueSeverity RequireSeverity(IssueSeverity severity)
    {
        if (!Enum.IsDefined(severity))
        {
            throw new DomainException("Svårighetsgrad måste anges: Låg, Medel eller Hög.");
        }

        return severity;
    }

    // Hjälpmetod som kontrollerar en text som användaren har skrivit och lämnar tillbaka den rensad.
    // Den är "private static": bara den här klassen använder den, och den behöver inget enskilt problem.
    // fieldName är fältets namn på svenska och används i felmeddelandet.
    private static string RequireText(string? value, string fieldName, int maxLength)
    {
        // Saknas texten ska användaren få veta vilket fält det gäller (US-1.1, andra kriteriet).
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException($"{fieldName} måste anges.");
        }

        var trimmed = value.Trim();

        // En övre gräns skyddar databasen mot orimligt långa texter som skickas direkt till API:t.
        if (trimmed.Length > maxLength)
        {
            throw new DomainException($"{fieldName} får vara högst {maxLength} tecken.");
        }

        return trimmed;
    }
}
