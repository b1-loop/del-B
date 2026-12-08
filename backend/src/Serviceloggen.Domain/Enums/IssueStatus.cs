namespace Serviceloggen.Domain.Enums;

// De tre lägen som ett problem kan ha. Kunden sa att tre räcker (KF-5).
// Båda stängningslägena betyder att problemet är arkiverat och inte längre syns bland de öppna.
public enum IssueStatus
{
    // Öppen: problemet är loggat och inte stängt. Det följer med till nästa skift och nästa avgång.
    Open,

    // Åtgärdad: skiftledaren har stängt problemet och skrivit vad som gjordes.
    Resolved,

    // Kan inte åtgärdas ombord: stängt, men felet finns kvar och syns för ruttansvarig.
    CannotBeResolvedOnBoard
}
