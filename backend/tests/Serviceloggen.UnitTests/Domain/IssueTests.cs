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
            description: "Låset går inte att låsa",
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
            description: "Skylten sitter felvänd",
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
            new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, location, description, Now));

        // Så: felets text pekar ut vilket fält som saknas.
        Assert.Contains(expectedField, exception.Message);
    }

    // Historiken ska börja med en händelse av typen Skapad, med vem som loggade och när.
    [Fact]
    public void Constructor_NewIssue_HasCreatedEventInHistory()
    {
        // När: Ida (användare 7) loggar ett problem.
        var issue = new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, "Hytt 7312", "Låset går inte att låsa", Now);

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
        var issue = new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, "Hytt 7312", "Låset går inte att låsa", Now);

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
        var issue = new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, "Hytt 7312", "Låset går inte att låsa", Now);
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
        var issue = new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, "Hytt 7312", "Låset går inte att låsa", Now);

        // När och Så: en tom kommentar kastar ett regelbrott.
        Assert.Throws<DomainException>(() => issue.AddComment(userId: 8, blankComment, Now.AddMinutes(30)));

        // Så: inget har lagts till i historiken.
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
            new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, tooLongLocation, "Text", Now));
    }
}
