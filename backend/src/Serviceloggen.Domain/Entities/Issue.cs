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

    // Läget just nu. Ett nytt problem är alltid öppet.
    public IssueStatus Status { get; private set; }

    // När problemet loggades, i UTC.
    public DateTime CreatedAt { get; private set; }

    // Loggar ett nytt problem (US-1.1). Statusen är ingen parameter:
    // den som loggar kan inte välja något annat än Öppen.
    public Issue(
        int workplaceId,
        int? departureId,
        int categoryId,
        int createdById,
        string location,
        string description,
        DateTime createdAt)
    {
        // Platsen och beskrivningen kontrolleras och rensas på mellanslag i kanterna.
        Location = RequireText(location, "Plats", MaxLocationLength);
        Description = RequireText(description, "Beskrivning", MaxDescriptionLength);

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
