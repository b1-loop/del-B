namespace Serviceloggen.Domain.Enums;

// Vilken sorts händelse en rad i ett problems historik är.
public enum IssueEventType
{
    // Problemet loggades. Det är alltid den första händelsen.
    Created,

    // Någon lade till en kommentar, t.ex. "tekniker kallad" (US-1.5).
    Comment,

    // Skiftledaren stängde problemet och skrev vad som gjordes (US-1.6).
    Closed
}
