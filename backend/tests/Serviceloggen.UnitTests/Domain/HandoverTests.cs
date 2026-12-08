using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.UnitTests.Domain;

// Enhetstester för entiteten Handover.
// De bevisar acceptanskriterierna för att lämna över (US-2.1) och kvittera (US-2.2).
public class HandoverTests
{
    // En påhittad tidpunkt för överlämningen: skiftbytet 22:00, i UTC.
    private static readonly DateTime HandedOverAt = new(2026, 12, 8, 22, 0, 0, DateTimeKind.Utc);

    // Hjälpmetod: en okvitterad överlämning från skift 2 till skift 3, gjord av Anton (användare 9).
    private static Handover CreateHandover()
    {
        return new Handover(fromShiftId: 2, toShiftId: 3, handedOverById: 9, "Tekniker kommer 06:00", HandedOverAt);
    }

    // US-2.1, andra kriteriet: överlämningen sparas med kommentaren, tiden och vem som lämnade över.
    [Fact]
    public void Constructor_ValidValues_IsSavedAndNotAcknowledged()
    {
        // När: Anton lämnar över skift 2 till skift 3.
        var handover = CreateHandover();

        // Så: kommentaren, tiden och vem som lämnade över är sparade.
        Assert.Equal("Tekniker kommer 06:00", handover.Comment);
        Assert.Equal(HandedOverAt, handover.HandedOverAt);
        Assert.Equal(9, handover.HandedOverById);
        Assert.Equal(2, handover.FromShiftId);
        Assert.Equal(3, handover.ToShiftId);

        // Så: överlämningen är okvitterad från början.
        Assert.False(handover.IsAcknowledged);
        Assert.Null(handover.AcknowledgedById);
        Assert.Null(handover.AcknowledgedAt);
    }

    // En överlämning utan kommentar ska nekas.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_BlankComment_ThrowsDomainException(string blankComment)
    {
        // När och Så: att lämna över utan kommentar kastar ett regelbrott.
        Assert.Throws<DomainException>(() =>
            new Handover(fromShiftId: 2, toShiftId: 3, handedOverById: 9, blankComment, HandedOverAt));
    }

    // US-2.2: när mottagaren kvitterar sparas vem som kvitterade och när,
    // så att den som lämnade över kan se namnet och tiden.
    [Fact]
    public void Acknowledge_ByAnotherShiftLeader_SavesWhoAndWhen()
    {
        // Givet: en okvitterad överlämning från Anton (användare 9).
        var handover = CreateHandover();
        var acknowledgedAt = HandedOverAt.AddMinutes(12);

        // När: nästa skiftledare (användare 10) kvitterar tolv minuter senare.
        handover.Acknowledge(userId: 10, acknowledgedAt);

        // Så: överlämningen är kvitterad, med vem och när.
        Assert.True(handover.IsAcknowledged);
        Assert.Equal(10, handover.AcknowledgedById);
        Assert.Equal(acknowledgedAt, handover.AcknowledgedAt);
    }

    // Den som lämnade över kan inte kvittera själv. Då vore kvitteringen inget bevis på att någon annan har läst.
    [Fact]
    public void Acknowledge_BySender_ThrowsAndStaysUnacknowledged()
    {
        // Givet: en okvitterad överlämning från Anton (användare 9).
        var handover = CreateHandover();

        // När och Så: Anton försöker kvittera sin egen överlämning och nekas.
        Assert.Throws<DomainException>(() => handover.Acknowledge(userId: 9, HandedOverAt.AddMinutes(1)));

        // Så: överlämningen är fortfarande okvitterad.
        Assert.False(handover.IsAcknowledged);
    }

    // En överlämning kan bara kvitteras en gång. Den första kvitteringen gäller.
    [Fact]
    public void Acknowledge_Twice_ThrowsAndKeepsFirstAcknowledgement()
    {
        // Givet: en överlämning som användare 10 kvitterade efter tolv minuter.
        var handover = CreateHandover();
        var firstAcknowledgedAt = HandedOverAt.AddMinutes(12);
        handover.Acknowledge(userId: 10, firstAcknowledgedAt);

        // När och Så: ett nytt försök att kvittera, av någon annan och senare, nekas.
        Assert.Throws<DomainException>(() => handover.Acknowledge(userId: 11, HandedOverAt.AddMinutes(50)));

        // Så: den första kvitteringen står kvar.
        Assert.Equal(10, handover.AcknowledgedById);
        Assert.Equal(firstAcknowledgedAt, handover.AcknowledgedAt);
    }
}
