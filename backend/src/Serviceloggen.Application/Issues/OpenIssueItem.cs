using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Issues;

// En rad i listan över öppna problem (US-1.4), så som startvyn visar den:
// "Hytt 7312 – Hytt · Hög · 19:10 · Ida".
// Det här är ingen entitet utan en läsmodell: en färdig sammanställning av det listan behöver,
// hämtat från tre tabeller (problem, kategori och användare). Den har inga regler och sparas aldrig.
// Beskrivningen och historiken är inte med. De hämtas först när någon öppnar ett enskilt problem.
// "record" är en kort form för en klass som bara bär data och inte kan ändras efter att den skapats.
public record OpenIssueItem(
    // Problemets id, så att vyn kan länka till detaljsidan.
    int Id,
    // Var problemet finns, t.ex. "Hytt 7312".
    string Location,
    // Kategorins namn, t.ex. "Hytt". Kommer från tabellen Categories.
    string CategoryName,
    // Namnet på den som loggade. Kommer från tabellen Users.
    string CreatedByName,
    // När problemet loggades, i UTC. Ett problem från en tidigare avgång visar på så sätt
    // hur länge det har följt med (US-1.4, andra kriteriet).
    DateTime CreatedAt,
    // Sant om problemet är återkommande (KF-6). Sådana visas före andra med samma svårighetsgrad.
    bool IsRecurring,
    // Låg, Medel eller Hög (S3). Problem med Hög visas överst i listan (S8).
    IssueSeverity Severity);
