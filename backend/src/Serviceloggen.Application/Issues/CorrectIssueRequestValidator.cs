using FluentValidation;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Application.Issues;

// Reglerna för det som formuläret "Rätta problem" skickar in (US-1.8, fjärde kriteriet):
// töms kategori, plats, svårighetsgrad eller beskrivning ska användaren få veta vilka fält det gäller.
// Reglerna och texterna är desamma som i LogIssueRequestValidator, eftersom det är samma fyra fält.
// De står ändå i en egen klass: en validator gäller en sorts anrop, och de två anropen är olika typer.
public class CorrectIssueRequestValidator : AbstractValidator<CorrectIssueRequest>
{
    public CorrectIssueRequestValidator()
    {
        // Att id:t hör till en kategori som finns kontrolleras i användningsfallet, eftersom det kräver en fråga till databasen.
        RuleFor(request => request.CategoryId)
            .NotNull().WithMessage("Välj en kategori.");

        // NotEmpty underkänner null, tom text och text med bara mellanslag.
        RuleFor(request => request.Location)
            .NotEmpty().WithMessage("Plats måste anges.")
            .MaximumLength(Issue.MaxLocationLength).WithMessage($"Plats får vara högst {Issue.MaxLocationLength} tecken.");

        RuleFor(request => request.Description)
            .NotEmpty().WithMessage("Beskrivning måste anges.")
            .MaximumLength(Issue.MaxDescriptionLength).WithMessage($"Beskrivning får vara högst {Issue.MaxDescriptionLength} tecken.");

        // Cascade(Stop) gör att bara det första felet rapporteras, så att ett saknat värde inte ger två meddelanden.
        // IsInEnum underkänner ett tal som inte är någon nivå, t.ex. 7.
        RuleFor(request => request.Severity)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Välj svårighetsgrad: Låg, Medel eller Hög.")
            .IsInEnum().WithMessage("Välj svårighetsgrad: Låg, Medel eller Hög.");
    }
}
