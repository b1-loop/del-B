using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Handovers;

// En överlämning så som den visas för den som ska kvittera den, och för den som lämnade över (US-2.2).
// Det här är en läsmodell: en färdig sammanställning ur flera tabeller (överlämningen, användarna, problemen
// och kategorierna). Den har inga regler och sparas aldrig. Reglerna finns i entiteten Handover.
public record HandoverDetails(
    // Överlämningens id. Det står i adressen när överlämningen kvitteras.
    int Id,
    // Namnet på skiftledaren som lämnade över.
    string HandedOverByName,
    // När överlämningen gjordes, i UTC.
    DateTime HandedOverAt,
    // Kommentaren till nästa skift, t.ex. "Tekniker kommer 06:00".
    string Comment,
    // Namnet på den som kvitterade. null tills överlämningen är kvitterad.
    string? AcknowledgedByName,
    // När överlämningen kvitterades, i UTC. null tills den är kvitterad.
    // Skillnaden mot HandedOverAt är det mätvärdet "kvitterad inom 30 minuter" räknas på.
    DateTime? AcknowledgedAt,
    // Problemen som följde med.
    IReadOnlyList<HandoverIssueItem> Issues)
{
    // Sant om överlämningen är försenad: inte kvitterad efter 30 minuter (US-2.3). Då visar appen en påminnelse.
    // Värdet beror på vad klockan är och hämtas därför inte ur databasen. HandoverService fyller i det
    // med regeln i HandoverReminder, just innan svaret lämnas ut.
    public bool IsOverdue { get; init; }
}

// Ett problem som följde med i en överlämning.
// Vilka problem som står här är en ögonblicksbild: de som var öppna när skiftet lämnades över.
// Statusen är däremot den som gäller nu, så att mottagaren ser om något har stängts sedan dess.
public record HandoverIssueItem(
    // Problemets id, så att vyn kan länka till problemets sida.
    int Id,
    // Var problemet finns, t.ex. "Hytt 7312".
    string Location,
    // Kategorins namn, t.ex. "Hytt".
    string CategoryName,
    // Sant om problemet är återkommande (KF-6).
    bool IsRecurring,
    // Låg, Medel eller Hög (S3). Problem med Hög står först, som i listan över öppna problem.
    IssueSeverity Severity,
    // Problemets status just nu.
    IssueStatus Status);
