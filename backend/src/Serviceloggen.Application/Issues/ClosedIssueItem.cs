using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Issues;

// En träff i arkivet (US-3.3), så som wireframe V9 visar den:
// "Hytt 7312 – Hytt · Åtgärdad 12 nov · Bytte låscylinder".
// Precis som OpenIssueItem är det en läsmodell: en färdig rad till en lista, utan regler, som aldrig sparas.
// Skillnaden mot OpenIssueItem är vad raden berättar. En öppen rad säger vem som loggade och när.
// En stängd rad säger hur det gick: vilken status problemet fick, när, av vem och vad som gjordes.
public record ClosedIssueItem(
    // Problemets id, så att vyn kan länka till detaljsidan med hela historiken.
    int Id,
    // Var problemet fanns, t.ex. "Hytt 7312".
    string Location,
    // Kategorins namn, t.ex. "Hytt".
    string CategoryName,
    // Åtgärdad eller Kan inte åtgärdas ombord. Aldrig Öppen: öppna problem finns inte i arkivet.
    IssueStatus Status,
    // När problemet stängdes, i UTC.
    DateTime ClosedAt,
    // Namnet på skiftledaren som stängde.
    string ClosedByName,
    // Kommentaren som skrevs när problemet stängdes, alltså "vad som gjordes". Den krävs alltid vid stängning (KF-1).
    string ClosingComment);
