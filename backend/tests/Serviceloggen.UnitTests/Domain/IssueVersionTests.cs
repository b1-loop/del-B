using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.UnitTests.Domain;

// Enhetstester för problemets versionsnummer. Numret ökas vid varje ändring och används för att upptäcka
// att någon annan har ändrat problemet under tiden (US-1.6, fjärde kriteriet).
public class IssueVersionTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);

    private static Issue CreateOpenIssue()
    {
        return new Issue(workplaceId: 1, departureId: 3, categoryId: 2, createdById: 7, "Hytt 7312", "Låset går inte att låsa", severity: IssueSeverity.Medium, Now);
    }

    // Ett nytt problem har version 1.
    [Fact]
    public void Constructor_NewIssue_HasVersionOne()
    {
        Assert.Equal(1, CreateOpenIssue().Version);
    }

    // Varje kommentar ger en ny version. Det är så den som tittar på en gammal version kan upptäckas.
    [Fact]
    public void AddComment_EachComment_IncreasesVersionByOne()
    {
        var issue = CreateOpenIssue();

        issue.AddComment(userId: 7, "Tekniker kallad.", Now.AddMinutes(5));
        Assert.Equal(2, issue.Version);

        issue.AddComment(userId: 8, "Tekniker är här.", Now.AddMinutes(10));
        Assert.Equal(3, issue.Version);
    }

    // Att stänga problemet är också en ändring och ger en ny version.
    [Fact]
    public void Close_OpenIssue_IncreasesVersionByOne()
    {
        var issue = CreateOpenIssue();

        issue.Close(userId: 8, IssueStatus.Resolved, "Bytte låscylinder.", Now.AddMinutes(5));

        Assert.Equal(2, issue.Version);
    }

    // En ändring som nekas ändrar ingenting, alltså inte heller versionen.
    [Fact]
    public void RejectedChanges_DoNotIncreaseVersion()
    {
        var issue = CreateOpenIssue();

        // En tom kommentar och en stängning utan kommentar nekas båda.
        Assert.Throws<DomainException>(() => issue.AddComment(userId: 7, "   ", Now.AddMinutes(5)));
        Assert.Throws<DomainException>(() => issue.Close(userId: 8, IssueStatus.Resolved, "", Now.AddMinutes(5)));
        Assert.Equal(1, issue.Version);

        // Ett stängt problem kan varken kommenteras eller stängas igen.
        issue.Close(userId: 8, IssueStatus.Resolved, "Bytte låscylinder.", Now.AddMinutes(10));
        Assert.Throws<DomainException>(() => issue.AddComment(userId: 7, "Ett tillägg.", Now.AddMinutes(15)));
        Assert.Throws<DomainException>(() => issue.Close(userId: 8, IssueStatus.CannotBeResolvedOnBoard, "Igen.", Now.AddMinutes(15)));
        Assert.Equal(2, issue.Version);
    }

    // Att märka problemet som återkommande görs innan det sparas första gången och räknas inte som en ändring.
    [Fact]
    public void MarkAsRecurring_DoesNotIncreaseVersion()
    {
        var issue = CreateOpenIssue();

        issue.MarkAsRecurring();

        Assert.Equal(1, issue.Version);
    }
}
