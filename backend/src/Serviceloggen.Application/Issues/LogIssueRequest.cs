using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Issues;

// Det som formuläret "Logga problem" skickar in (US-1.1): kategori, plats, beskrivning och svårighetsgrad.
// Det är en DTO för inkommande data. Den har inga regler själv. Reglerna står i LogIssueRequestValidator.
// Klassen ligger i Application, eftersom validatorn ligger här och måste känna till den.
// Lägg märke till vad som INTE finns med: arbetsplats, avgång, status, tid och vem som loggar.
// Det bestämmer servern (arbetsplatsen ur adressen, personen ur token, tiden ur klockan),
// så att ingen kan logga i någon annans namn eller med en påhittad tid.
// Frågetecknen gör alla fält valfria i själva klassen. Då når även ett ofullständigt anrop fram
// till validatorn, som kan svara med ett svenskt meddelande per fält som saknas.
public record LogIssueRequest(
    // Id för den valda kategorin, från GET /api/categories.
    int? CategoryId,
    // Var problemet finns, t.ex. "Hytt 7312".
    string? Location,
    // Vad som är fel.
    string? Description,
    // Hur allvarligt problemet är: "Low", "Medium" eller "High" (S3). Inget är förvalt, så användaren måste välja.
    // "= null" gör att ett anrop utan fältet når validatorn, som svarar att svårighetsgraden saknas.
    IssueSeverity? Severity = null,
    // Sant när användaren har sett varningen om att samma problem redan är öppet och valt "Spara ändå" (US-1.3).
    // "= false" är ett standardvärde: skickas fältet inte med gäller false, och då görs kontrollen.
    bool ConfirmDuplicate = false);
