using FluentValidation;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Application.Issues;

// Reglerna för det som formuläret "Logga problem" skickar in (US-1.1, andra kriteriet):
// saknas kategori, plats eller beskrivning ska användaren få veta vilka fält det gäller.
// Klassen ärver från AbstractValidator, som kommer från paketet FluentValidation. Reglerna skrivs i konstruktorn,
// och paketet kör alla regler och samlar felen i en lista. Det är skillnaden mot kontrollerna i Issue,
// som stannar vid det första felet. De finns kvar som ett sista skydd.
public class LogIssueRequestValidator : AbstractValidator<LogIssueRequest>
{
    public LogIssueRequestValidator()
    {
        // Kategorin måste vara vald. Att id:t också hör till en kategori som finns kontrolleras i användningsfallet,
        // eftersom det kräver en fråga till databasen.
        RuleFor(request => request.CategoryId)
            .NotNull().WithMessage("Välj en kategori.");

        // NotEmpty underkänner null, tom text och text med bara mellanslag.
        // Maxlängden hämtas från Issue, så att den står på ett enda ställe.
        RuleFor(request => request.Location)
            .NotEmpty().WithMessage("Plats måste anges.")
            .MaximumLength(Issue.MaxLocationLength).WithMessage($"Plats får vara högst {Issue.MaxLocationLength} tecken.");

        RuleFor(request => request.Description)
            .NotEmpty().WithMessage("Beskrivning måste anges.")
            .MaximumLength(Issue.MaxDescriptionLength).WithMessage($"Beskrivning får vara högst {Issue.MaxDescriptionLength} tecken.");

        // Svårighetsgraden måste vara vald (S3). IsInEnum underkänner också ett tal som inte är någon nivå, t.ex. 7.
        // Ett anrop kan skicka nivån som tal i stället för text, så den kontrollen behövs.
        // Cascade(Stop) gör att bara det första felet rapporteras, så att ett saknat värde inte ger två meddelanden.
        RuleFor(request => request.Severity)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Välj svårighetsgrad: Låg, Medel eller Hög.")
            .IsInEnum().WithMessage("Välj svårighetsgrad: Låg, Medel eller Hög.");
    }
}
