using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.UnitTests.Domain;

// Enhetstester för entiteten Issue.
// De bevisar acceptanskriterierna för att logga ett problem (US-1.1 och US-1.7).
public class IssueTests
{
    // En påhittad tidpunkt som testerna använder som "nu", i UTC.
    private static readonly DateTime Now = new(2026, 12, 8, 19, 10, 0, DateTimeKind.Utc);

    // US-1.1, första kriteriet: ett problem ombord sparas med status Öppen,
    // fartyget, den pågående avgången, tiden och vem som loggade.
    [Fact]
    public void Constructor_ShipIssue_IsOpenWithAllValues()
    {
        // När: Ida (användare 7) loggar ett problem på fartyget (arbetsplats 1) under avgång 3.
        var issue = new Issue(
            workplaceId: 1,
            departureId: 3,
            categoryId: 2,
            createdById: 7,
            location: "Hytt 7312",
            description: "Låset går inte att låsa", severity: IssueSeverity.Medium,
            createdAt: Now);

        // Så: problemet är öppet och har alla värden.
        Assert.Equal(IssueStatus.Open, issue.Status);
        Assert.Equal(1, issue.WorkplaceId);
        Assert.Equal(3, issue.DepartureId);
        Assert.Equal(2, issue.CategoryId);
        Assert.Equal(7, issue.CreatedById);
        Assert.Equal("Hytt 7312", issue.Location);
        Assert.Equal("Låset går inte att låsa", issue.Description);
        Assert.Equal(Now, issue.CreatedAt);
    }

    // US-1.7, första kriteriet: ett problem i terminalen kopplas till terminalen och inte till någon avgång.
    [Fact]
    public void Constructor_TerminalIssue_HasNoDeparture()
    {
        // När: Omar loggar ett problem i terminalen (arbetsplats 2) utan avgång.
        var issue = new Issue(
            workplaceId: 2,
            departureId: null,
            categoryId: 4,
            createdById: 8,
            location: "Gate B",
            description: "Skylten sitter felvänd", severity: IssueSeverity.Medium,
            createdAt: Now);

        // Så: problemet hör till terminalen, saknar avgång och är öppet.
        Assert.Equal(2, issue.WorkplaceId);
        Assert.Null(issue.DepartureId);
        Assert.Equal(IssueStatus.Open, issue.Status);
    }

    // US-1.1, andra kriteriet: saknas plats eller beskrivning sparas inget, och användaren får veta vad som saknas.
    // Varje rad anger plats, beskrivning och vilket ord felmeddelandet ska innehålla.
    [Theory]
    [InlineData("", "Låset går inte att låsa", "Plats")]
    [InlineData("   ", "Låset går inte att låsa", "Plats")]
    [InlineData("Hytt 7312", "", "Beskrivning")]
    [InlineData("Hytt 7312", "   ", "Beskrivning")]
    public void Constructor_BlankLocationOrDescription_ThrowsDomainException(
        string location, string description, string expectedField)
    {
        // När och Så: att logga problemet ska kasta ett regelbrott.
        var exception = Assert.Throws<DomainException>(() =>
            new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, location, description, severity: IssueSeverity.Medium, Now));

        // Så: felets text pekar ut vilket fält som saknas.
        Assert.Contains(expectedField, exception.Message);
    }

    // US-1.1, första kriteriet: problemet sparas med den svårighetsgrad som valdes (S3).
    // Alla tre nivåerna provas, så att ingen av dem byts mot en annan på vägen.
    [Theory]
    [InlineData(IssueSeverity.Low)]
    [InlineData(IssueSeverity.Medium)]
    [InlineData(IssueSeverity.High)]
    public void Constructor_WithSeverity_KeepsTheChosenLevel(IssueSeverity severity)
    {
        // När: ett problem loggas med nivån.
        var issue = new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, "Hytt 7312", "Låset går inte att låsa", severity, Now);

        // Så: problemet har just den nivån.
        Assert.Equal(severity, issue.Severity);
    }

    // US-1.1, andra kriteriet: saknas svårighetsgraden sparas inget, och användaren får veta vad som saknas.
    // 0 är vad som kommer in när ingen nivå har valts. 7 och -1 är tal som inte är någon nivå.
    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(-1)]
    public void Constructor_MissingOrUnknownSeverity_ThrowsDomainException(int value)
    {
        // När och Så: att logga problemet ska kasta ett regelbrott.
        var exception = Assert.Throws<DomainException>(() =>
            new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, "Hytt 7312", "Låset går inte att låsa", (IssueSeverity)value, Now));

        // Så: felets text pekar ut svårighetsgraden och säger vilka nivåer som finns.
        Assert.Contains("Svårighetsgrad", exception.Message);
        Assert.Contains("Låg, Medel eller Hög", exception.Message);
    }

    // Historiken ska börja med en händelse av typen Skapad, med vem som loggade och när.
    [Fact]
    public void Constructor_NewIssue_HasCreatedEventInHistory()
    {
        // När: Ida (användare 7) loggar ett problem.
        var issue = new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, "Hytt 7312", "Låset går inte att låsa", severity: IssueSeverity.Medium, Now);

        // Så: historiken har exakt en händelse. Assert.Single kräver det och lämnar tillbaka händelsen.
        var createdEvent = Assert.Single(issue.Events);
        Assert.Equal(IssueEventType.Created, createdEvent.Type);
        Assert.Equal(7, createdEvent.UserId);
        Assert.Equal(IssueStatus.Open, createdEvent.ToStatus);
        Assert.Equal(Now, createdEvent.At);
        Assert.Null(createdEvent.Comment);
    }

    // MB-2: historiken går bara att lägga till i genom problemets egna metoder.
    // Den som får tag på listan utifrån ska inte kunna tömma den eller ta bort något.
    [Fact]
    public void Events_ModifiedFromOutside_Throws()
    {
        // Givet: ett problem med sin första händelse.
        var issue = new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, "Hytt 7312", "Låset går inte att låsa", severity: IssueSeverity.Medium, Now);

        // När: någon försöker behandla historiken som en vanlig lista som går att ändra.
        var history = (ICollection<IssueEvent>)issue.Events;

        // Så: både att tömma listan och att ta bort en händelse nekas, och historiken är orörd.
        Assert.Throws<NotSupportedException>(() => history.Clear());
        Assert.Throws<NotSupportedException>(() => history.Remove(issue.Events.First()));
        Assert.Single(issue.Events);
    }

    // US-1.5, första kriteriet: en kommentar på ett öppet problem syns i historiken med vem och när.
    [Fact]
    public void AddComment_OpenIssue_AddsCommentToHistory()
    {
        // Givet: ett öppet problem som Ida (användare 7) loggade 19:10.
        var issue = new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, "Hytt 7312", "Låset går inte att låsa", severity: IssueSeverity.Medium, Now);
        var commentedAt = Now.AddMinutes(30);

        // När: Omar (användare 8) kommenterar en halvtimme senare.
        issue.AddComment(userId: 8, "  Tekniker kallad  ", commentedAt);

        // Så: historiken har två händelser, och den sista är kommentaren med vem, text och tid.
        Assert.Equal(2, issue.Events.Count);
        var commentEvent = issue.Events.Last();
        Assert.Equal(IssueEventType.Comment, commentEvent.Type);
        Assert.Equal(8, commentEvent.UserId);
        Assert.Equal("Tekniker kallad", commentEvent.Comment);
        Assert.Equal(commentedAt, commentEvent.At);

        // Så: en kommentar byter inte status. Problemet är fortfarande öppet.
        Assert.Null(commentEvent.ToStatus);
        Assert.Equal(IssueStatus.Open, issue.Status);
    }

    // US-1.5, andra kriteriet: en tom kommentar sparas inte.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AddComment_BlankComment_ThrowsAndAddsNothing(string blankComment)
    {
        // Givet: ett öppet problem med bara händelsen Skapad.
        var issue = new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, "Hytt 7312", "Låset går inte att låsa", severity: IssueSeverity.Medium, Now);

        // När och Så: en tom kommentar kastar ett regelbrott.
        Assert.Throws<DomainException>(() => issue.AddComment(userId: 8, blankComment, Now.AddMinutes(30)));

        // Så: inget har lagts till i historiken.
        Assert.Single(issue.Events);
    }

    // Hjälpmetod för testerna nedan: skapar ett öppet problem som Ida (användare 7) loggade 19:10.
    // Den finns för att varje test ska kunna börja med en kort rad i stället för sju argument.
    private static Issue CreateOpenIssue()
    {
        return new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, "Hytt 7312", "Låset går inte att låsa", severity: IssueSeverity.Medium, Now);
    }

    // US-1.6, första kriteriet: skiftledaren skriver "Bytte låscylinder" och väljer Åtgärdad.
    // Problemet får statusen, kommentaren sparas i historiken och problemet är arkiverat.
    [Fact]
    public void Close_AsResolvedWithComment_ClosesIssueAndAddsHistory()
    {
        // Givet: ett öppet problem.
        var issue = CreateOpenIssue();
        var closedAt = Now.AddHours(1);

        // När: Anton (användare 9) stänger det som Åtgärdad.
        issue.Close(userId: 9, IssueStatus.Resolved, "Bytte låscylinder", closedAt);

        // Så: statusen är Åtgärdad, och det syns vem som stängde och när.
        Assert.Equal(IssueStatus.Resolved, issue.Status);
        Assert.Equal(9, issue.ClosedById);
        Assert.Equal(closedAt, issue.ClosedAt);

        // Så: sista händelsen i historiken är stängningen med kommentaren.
        var closedEvent = issue.Events.Last();
        Assert.Equal(IssueEventType.Closed, closedEvent.Type);
        Assert.Equal(IssueStatus.Resolved, closedEvent.ToStatus);
        Assert.Equal("Bytte låscylinder", closedEvent.Comment);
        Assert.Equal(9, closedEvent.UserId);
    }

    // US-1.6, andra kriteriet: ett problem som inte går att lösa ombord arkiveras med den statusen.
    [Fact]
    public void Close_AsCannotBeResolvedOnBoard_SetsThatStatus()
    {
        // Givet: ett öppet problem.
        var issue = CreateOpenIssue();

        // När: skiftledaren stänger det som Kan inte åtgärdas ombord.
        issue.Close(userId: 9, IssueStatus.CannotBeResolvedOnBoard, "Dörren måste bytas på varvet", Now.AddHours(1));

        // Så: problemet har den statusen och är stängt.
        Assert.Equal(IssueStatus.CannotBeResolvedOnBoard, issue.Status);
        Assert.NotNull(issue.ClosedAt);
    }

    // US-1.6, tredje kriteriet: utan kommentar nekas stängningen, och problemet är fortfarande öppet.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Close_BlankComment_ThrowsAndIssueStaysOpen(string blankComment)
    {
        // Givet: ett öppet problem.
        var issue = CreateOpenIssue();

        // När och Så: att stänga utan kommentar kastar ett regelbrott som ber om en förklaring.
        var exception = Assert.Throws<DomainException>(() =>
            issue.Close(userId: 9, IssueStatus.Resolved, blankComment, Now.AddHours(1)));
        Assert.Contains("vad som gjordes", exception.Message);

        // Så: ingenting har ändrats. Problemet är öppet och historiken har bara händelsen Skapad.
        Assert.Equal(IssueStatus.Open, issue.Status);
        Assert.Null(issue.ClosedAt);
        Assert.Single(issue.Events);
    }

    // Ett problem kan inte "stängas" till statusen Öppen. Det finns bara två sätt att stänga.
    [Fact]
    public void Close_WithStatusOpen_Throws()
    {
        // Givet: ett öppet problem.
        var issue = CreateOpenIssue();

        // När och Så: att ange Öppen som ny status nekas.
        Assert.Throws<DomainException>(() => issue.Close(userId: 9, IssueStatus.Open, "En kommentar", Now.AddHours(1)));
    }

    // Ett stängt problem är arkiverat och kan inte stängas en gång till med en annan status.
    [Fact]
    public void Close_AlreadyClosedIssue_ThrowsAndKeepsFirstClosing()
    {
        // Givet: ett problem som redan är stängt som Åtgärdad.
        var issue = CreateOpenIssue();
        issue.Close(userId: 9, IssueStatus.Resolved, "Bytte låscylinder", Now.AddHours(1));

        // När och Så: ett nytt försök att stänga nekas.
        Assert.Throws<DomainException>(() =>
            issue.Close(userId: 9, IssueStatus.CannotBeResolvedOnBoard, "Ångrade mig", Now.AddHours(2)));

        // Så: den första stängningen gäller, och historiken har fortfarande två händelser.
        Assert.Equal(IssueStatus.Resolved, issue.Status);
        Assert.Equal(2, issue.Events.Count);
    }

    // MB-2: historiken för ett stängt problem ska inte kunna byggas på. Ett stängt problem kan inte kommenteras.
    [Fact]
    public void AddComment_ClosedIssue_ThrowsAndAddsNothing()
    {
        // Givet: ett stängt problem med två händelser, Skapad och Stängd.
        var issue = CreateOpenIssue();
        issue.Close(userId: 9, IssueStatus.Resolved, "Bytte låscylinder", Now.AddHours(1));

        // När och Så: en kommentar efter stängningen nekas.
        Assert.Throws<DomainException>(() => issue.AddComment(userId: 8, "En sen kommentar", Now.AddHours(2)));

        // Så: historiken är oförändrad.
        Assert.Equal(2, issue.Events.Count);
    }

    // KF-6: ett nytt problem är inte återkommande. Det blir det först när det markeras.
    [Fact]
    public void Constructor_NewIssue_IsNotRecurring()
    {
        // När: ett problem loggas.
        var issue = CreateOpenIssue();

        // Så: det är inte markerat som återkommande.
        Assert.False(issue.IsRecurring);
    }

    // KF-6: markeringen sätts, och den ändrar varken statusen eller historiken.
    [Fact]
    public void MarkAsRecurring_OpenIssue_SetsFlagAndChangesNothingElse()
    {
        // Givet: ett nytt problem med en händelse, Skapad.
        var issue = CreateOpenIssue();

        // När: problemet markeras som återkommande.
        issue.MarkAsRecurring();

        // Så: markeringen är satt, och problemet är fortfarande öppet med samma historik.
        Assert.True(issue.IsRecurring);
        Assert.Equal(IssueStatus.Open, issue.Status);
        Assert.Single(issue.Events);
    }

    // US-1.8, tredje kriteriet: märket kan tas bort igen, och det ändrar varken statusen, historiken eller versionen.
    [Fact]
    public void UnmarkAsRecurring_RecurringIssue_ClearsFlagAndChangesNothingElse()
    {
        var issue = CreateOpenIssue();
        issue.MarkAsRecurring();

        issue.UnmarkAsRecurring();

        Assert.False(issue.IsRecurring);
        Assert.Equal(IssueStatus.Open, issue.Status);
        Assert.Single(issue.Events);
        Assert.Equal(1, issue.Version);
    }

    // Ett problem att rätta i testerna nedanför: Ida (7) loggar fel hyttnummer i kategori 2 med Låg.
    private static Issue CreateIssueToCorrect()
    {
        return new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, "Hytt 7321", "Låset går inte att låsa", IssueSeverity.Low, Now);
    }

    // US-1.8, första kriteriet: de nya uppgifterna gäller, och historiken visar vem som rättade,
    // när, och vad som stod förut. MB-7, femte punkten: det går inte att rätta utan spår.
    [Fact]
    public void Correct_AllFourFieldsChanged_SetsNewValuesAndKeepsTheOldInHistory()
    {
        var issue = CreateIssueToCorrect();
        var at = Now.AddMinutes(20);

        // När: Ida rättar alla fyra fälten.
        var changed = issue.Correct(userId: 7, categoryId: 4, "Hytt 7312", "Låset går inte att låsa inifrån", IssueSeverity.High, at);

        // Så: de nya uppgifterna står på problemet.
        Assert.True(changed);
        Assert.Equal(4, issue.CategoryId);
        Assert.Equal("Hytt 7312", issue.Location);
        Assert.Equal("Låset går inte att låsa inifrån", issue.Description);
        Assert.Equal(IssueSeverity.High, issue.Severity);

        // Och: historiken har en ny rad med det som stod förut.
        Assert.Equal(2, issue.Events.Count);
        var correction = issue.Events.Last();
        Assert.Equal(IssueEventType.Corrected, correction.Type);
        Assert.Equal(7, correction.UserId);
        Assert.Equal(at, correction.At);
        Assert.Equal(2, correction.PreviousCategoryId);
        Assert.Equal("Hytt 7321", correction.PreviousLocation);
        Assert.Equal("Låset går inte att låsa", correction.PreviousDescription);
        Assert.Equal(IssueSeverity.Low, correction.PreviousSeverity);

        // Och: problemet är fortfarande öppet, med samma avsändare och samma tid.
        Assert.Equal(IssueStatus.Open, issue.Status);
        Assert.Null(correction.ToStatus);
        Assert.Equal(7, issue.CreatedById);
        Assert.Equal(Now, issue.CreatedAt);
    }

    // Bara det som ändrades sparas som "stod förut". De andra fälten är tomma i händelsen.
    [Fact]
    public void Correct_OnlyLocationChanged_StoresOnlyThePreviousLocation()
    {
        var issue = CreateIssueToCorrect();

        issue.Correct(userId: 7, categoryId: 2, "Hytt 7312", "Låset går inte att låsa", IssueSeverity.Low, Now.AddMinutes(5));

        var correction = issue.Events.Last();
        Assert.Equal("Hytt 7321", correction.PreviousLocation);
        Assert.Null(correction.PreviousCategoryId);
        Assert.Null(correction.PreviousSeverity);
        Assert.Null(correction.PreviousDescription);
    }

    // UC-9, flöde 4a: sparas inget nytt läggs ingen händelse till, och versionen är densamma.
    // Mellanslag runt texten räknas inte som en ändring.
    [Fact]
    public void Correct_NothingChanged_ReturnsFalseAndAddsNoEvent()
    {
        var issue = CreateIssueToCorrect();

        var changed = issue.Correct(userId: 7, categoryId: 2, "  Hytt 7321 ", "Låset går inte att låsa  ", IssueSeverity.Low, Now.AddMinutes(5));

        Assert.False(changed);
        Assert.Single(issue.Events);
        Assert.Equal(1, issue.Version);
    }

    // UC-9, flöde 4c: en rättning ger en ny version, så att någon med den gamla bilden får 409.
    [Fact]
    public void Correct_SomethingChanged_RaisesVersion()
    {
        var issue = CreateIssueToCorrect();

        issue.Correct(userId: 7, categoryId: 2, "Hytt 7312", "Låset går inte att låsa", IssueSeverity.Low, Now.AddMinutes(5));

        Assert.Equal(2, issue.Version);
    }

    // MB-7, tredje punkten: ett stängt problem kan inte rättas, och det är oförändrat efteråt.
    [Theory]
    [InlineData(IssueStatus.Resolved)]
    [InlineData(IssueStatus.CannotBeResolvedOnBoard)]
    public void Correct_ClosedIssue_ThrowsAndChangesNothing(IssueStatus closedAs)
    {
        var issue = CreateIssueToCorrect();
        issue.Close(userId: 8, closedAs, "Låset byttes.", Now.AddHours(1));

        Assert.Throws<DomainException>(() =>
            issue.Correct(userId: 8, categoryId: 4, "Hytt 9999", "Något helt annat", IssueSeverity.High, Now.AddHours(2)));

        Assert.Equal(2, issue.CategoryId);
        Assert.Equal("Hytt 7321", issue.Location);
        Assert.Equal("Låset går inte att låsa", issue.Description);
        Assert.Equal(IssueSeverity.Low, issue.Severity);
        Assert.Equal(2, issue.Events.Count);
        Assert.Equal(2, issue.Version);
    }

    // US-1.8, fjärde kriteriet: töms plats eller beskrivning sparas inget.
    [Theory]
    [InlineData("", "Låset går inte att låsa")]
    [InlineData("   ", "Låset går inte att låsa")]
    [InlineData("Hytt 7312", "")]
    [InlineData("Hytt 7312", "   ")]
    public void Correct_EmptyText_ThrowsAndChangesNothing(string location, string description)
    {
        var issue = CreateIssueToCorrect();

        Assert.Throws<DomainException>(() =>
            issue.Correct(userId: 7, categoryId: 4, location, description, IssueSeverity.High, Now.AddMinutes(5)));

        Assert.Equal(2, issue.CategoryId);
        Assert.Equal("Hytt 7321", issue.Location);
        Assert.Equal(IssueSeverity.Low, issue.Severity);
        Assert.Single(issue.Events);
        Assert.Equal(1, issue.Version);
    }

    // US-1.8, fjärde kriteriet: en svårighetsgrad som saknas (0) eller inte är någon nivå (7) nekas.
    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public void Correct_SeverityThatIsNoLevel_ThrowsAndChangesNothing(int severity)
    {
        var issue = CreateIssueToCorrect();

        Assert.Throws<DomainException>(() =>
            issue.Correct(userId: 7, categoryId: 2, "Hytt 7312", "Låset går inte att låsa", (IssueSeverity)severity, Now.AddMinutes(5)));

        Assert.Equal("Hytt 7321", issue.Location);
        Assert.Equal(IssueSeverity.Low, issue.Severity);
        Assert.Single(issue.Events);
    }

    // En för lång plats nekas vid rättning, precis som när problemet loggas.
    [Fact]
    public void Correct_TooLongLocation_ThrowsAndChangesNothing()
    {
        var issue = CreateIssueToCorrect();

        Assert.Throws<DomainException>(() =>
            issue.Correct(userId: 7, categoryId: 2, new string('a', Issue.MaxLocationLength + 1), "Text", IssueSeverity.Low, Now.AddMinutes(5)));

        Assert.Equal("Hytt 7321", issue.Location);
        Assert.Single(issue.Events);
    }

    // En plats som är längre än gränsen ska nekas, så att ingen kan fylla databasen med orimligt långa texter.
    [Fact]
    public void Constructor_TooLongLocation_ThrowsDomainException()
    {
        // Givet: en plats som är ett tecken längre än tillåtet.
        var tooLongLocation = new string('a', Issue.MaxLocationLength + 1);

        // När och Så: att logga problemet ska kasta ett regelbrott.
        Assert.Throws<DomainException>(() =>
            new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, tooLongLocation, "Text", severity: IssueSeverity.Medium, Now));
    }
}
