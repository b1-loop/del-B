using Serviceloggen.Application.Issues;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.UnitTests.Application.Issues;

// Enhetstester för reglerna i LogIssueRequestValidator. De körs utan API och utan databas:
// validatorn får ett anrop och svarar med en lista av fel.
public class LogIssueRequestValidatorTests
{
    private readonly LogIssueRequestValidator _validator = new();

    // Ett komplett anrop har inga fel.
    [Fact]
    public void Validate_CompleteRequest_HasNoErrors()
    {
        var request = new LogIssueRequest(CategoryId: 1, "Hytt 7312", "Låset går inte att låsa.", IssueSeverity.High);

        var result = _validator.Validate(request);

        Assert.True(result.IsValid);
    }

    // US-1.1, andra kriteriet: saknas allt får användaren veta alla fyra fälten på en gång, inte ett i taget.
    [Fact]
    public void Validate_EmptyRequest_ReportsAllFourFields()
    {
        var request = new LogIssueRequest(CategoryId: null, Location: null, Description: null);

        var result = _validator.Validate(request);

        Assert.False(result.IsValid);
        var messages = result.Errors.Select(error => error.ErrorMessage).ToList();
        Assert.Equal(4, messages.Count);
        Assert.Contains("Välj en kategori.", messages);
        Assert.Contains("Plats måste anges.", messages);
        Assert.Contains("Beskrivning måste anges.", messages);
        Assert.Contains("Välj svårighetsgrad: Låg, Medel eller Hög.", messages);
    }

    // Varje fel pekar ut sitt fält, så att formuläret kan visa felet vid rätt fält.
    [Theory]
    [InlineData(null, "Hytt 7312", "Beskrivning", IssueSeverity.Low, "CategoryId")]
    [InlineData(1, null, "Beskrivning", IssueSeverity.Low, "Location")]
    [InlineData(1, "Hytt 7312", null, IssueSeverity.Low, "Description")]
    [InlineData(1, "Hytt 7312", "Beskrivning", null, "Severity")]
    public void Validate_OneFieldMissing_ReportsOnlyThatField(int? categoryId, string? location, string? description, IssueSeverity? severity, string expectedField)
    {
        var result = _validator.Validate(new LogIssueRequest(categoryId, location, description, severity));

        var error = Assert.Single(result.Errors);
        Assert.Equal(expectedField, error.PropertyName);
    }

    // Text med bara mellanslag räknas som att fältet saknas.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_BlankLocationAndDescription_ReportsBoth(string blank)
    {
        var result = _validator.Validate(new LogIssueRequest(1, blank, blank, IssueSeverity.Low));

        var fields = result.Errors.Select(error => error.PropertyName).ToList();
        Assert.Equal(new[] { "Location", "Description" }, fields);
    }

    // S3: var och en av de tre nivåerna godkänns.
    [Theory]
    [InlineData(IssueSeverity.Low)]
    [InlineData(IssueSeverity.Medium)]
    [InlineData(IssueSeverity.High)]
    public void Validate_EachSeverityLevel_IsAccepted(IssueSeverity severity)
    {
        var result = _validator.Validate(new LogIssueRequest(1, "Hytt 7312", "Låset går inte att låsa.", severity));

        Assert.True(result.IsValid);
    }

    // Ett tal som inte är någon nivå ger ett enda fel, med samma text som när nivån saknas.
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(-1)]
    public void Validate_NumberThatIsNoLevel_ReportsSeverityOnce(int value)
    {
        var result = _validator.Validate(new LogIssueRequest(1, "Hytt 7312", "Låset går inte att låsa.", (IssueSeverity)value));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Severity", error.PropertyName);
        Assert.Equal("Välj svårighetsgrad: Låg, Medel eller Hög.", error.ErrorMessage);
    }

    // Gränsen för längden: exakt maxlängden går bra, ett tecken till gör det inte.
    [Fact]
    public void Validate_TextsAtTheLimit_AreAcceptedAndOneCharacterMoreIsNot()
    {
        var atLimit = new LogIssueRequest(1, new string('a', Issue.MaxLocationLength), new string('b', Issue.MaxDescriptionLength), IssueSeverity.Low);
        var tooLong = new LogIssueRequest(1, new string('a', Issue.MaxLocationLength + 1), new string('b', Issue.MaxDescriptionLength + 1), IssueSeverity.Low);

        Assert.True(_validator.Validate(atLimit).IsValid);

        var messages = _validator.Validate(tooLong).Errors.Select(error => error.ErrorMessage).ToList();
        Assert.Equal(new[] { "Plats får vara högst 100 tecken.", "Beskrivning får vara högst 1000 tecken." }, messages);
    }
}
