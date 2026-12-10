using Serviceloggen.Application.Issues;

namespace Serviceloggen.Application.Exceptions;

// Felet som kastas när någon försöker logga ett problem som redan är öppet:
// samma arbetsplats, samma kategori och samma plats (US-1.3).
// Det är en egen klass av två skäl. API:t ska kunna känna igen det och svara med 409 Conflict,
// och felet behöver bära med sig mer än en text: det befintliga problemet, så att appen kan visa det
// och låta användaren välja "Kommentera befintligt" eller "Spara ändå".
// Ingenting har sparats när felet kastas. Väljer användaren "Spara ändå" skickas anropet igen,
// med ConfirmDuplicate satt, och då görs ingen kontroll.
public class DuplicateIssueException : Exception
{
    // Texten som användaren ser. Den står här, så att testerna och API:t använder samma.
    public const string AlreadyOpen = "Det finns redan ett öppet problem på den här platsen.";

    public DuplicateIssueException(OpenIssueItem existingIssue) : base(AlreadyOpen)
    {
        ExistingIssue = existingIssue;
    }

    // Problemet som redan är öppet. Samma läsmodell som en rad i listan över öppna problem,
    // alltså inget som användaren inte redan får se på sin arbetsplats.
    public OpenIssueItem ExistingIssue { get; }
}
