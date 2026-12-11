using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.UnitTests.Domain;

// Enhetstester för entiteten PassengerMessage: reglerna för ett meddelande till passagerarna (US-4.1, US-4.2, MB-5).
public class PassengerMessageTests
{
    private static readonly DateTime SentAt = new(2026, 12, 10, 19, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime VisibleUntil = SentAt.AddHours(2);

    private static PassengerMessage Create(string text) => new(departureId: 5, createdById: 8, text, SentAt, VisibleUntil);

    // Ett giltigt meddelande sparar det som skickades in och är inte borttaget.
    [Fact]
    public void Constructor_ValidMessage_KeepsTheValues()
    {
        var message = Create("Restaurangen stänger 21:00 ikväll.");

        Assert.Equal(5, message.DepartureId);
        Assert.Equal(8, message.CreatedById);
        Assert.Equal("Restaurangen stänger 21:00 ikväll.", message.Text);
        Assert.Equal(SentAt, message.CreatedAt);
        Assert.Equal(VisibleUntil, message.VisibleUntil);
        Assert.False(message.Removed);
    }

    // US-4.1, andra kriteriet: ett tomt meddelande sparas inte, och användaren får veta varför.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\t")]
    public void Constructor_EmptyText_ThrowsDomainException(string text)
    {
        var exception = Assert.Throws<DomainException>(() => Create(text));

        Assert.Equal(PassengerMessage.TextRequired, exception.Message);
    }

    // Exakt 200 tecken går bra (KF-8).
    [Fact]
    public void Constructor_TextOfExactlyTwoHundredCharacters_IsAllowed()
    {
        var message = Create(new string('a', 200));

        Assert.Equal(200, message.Text.Length);
    }

    // US-4.1, andra kriteriet, och MB-5: 201 tecken nekas.
    [Fact]
    public void Constructor_TextOfTwoHundredAndOneCharacters_ThrowsDomainException()
    {
        var exception = Assert.Throws<DomainException>(() => Create(new string('a', 201)));

        Assert.Equal("Meddelandet får vara högst 200 tecken.", exception.Message);
    }

    // Blanktecken i kanterna tas bort och räknas inte mot gränsen.
    [Fact]
    public void Constructor_TextWithSurroundingWhitespace_IsTrimmedBeforeItIsMeasured()
    {
        var message = Create("  " + new string('a', 200) + "\n");

        Assert.Equal(new string('a', 200), message.Text);
    }

    // MB-5: HTML i texten är ingen regel för domänen att stoppa. Texten sparas ordagrant,
    // och det är vyn som ser till att den visas som text och aldrig körs.
    [Fact]
    public void Constructor_TextWithHtml_IsKeptAsWritten()
    {
        var message = Create("<script>alert(1)</script>");

        Assert.Equal("<script>alert(1)</script>", message.Text);
    }

    // Ett meddelande som redan har gått ut när det skickas skulle aldrig synas.
    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void Constructor_VisibleUntilNotAfterCreatedAt_ThrowsDomainException(int minutesAfterSending)
    {
        var exception = Assert.Throws<DomainException>(
            () => new PassengerMessage(5, 8, "Text.", SentAt, SentAt.AddMinutes(minutesAfterSending)));

        Assert.Equal(PassengerMessage.VisibleUntilMustBeLater, exception.Message);
    }

    // Lokal tid får aldrig sparas. Det är ett fel i koden, inte hos användaren.
    [Fact]
    public void Constructor_TimesNotInUtc_ThrowsArgumentException()
    {
        var local = new DateTime(2026, 12, 10, 19, 0, 0, DateTimeKind.Local);

        Assert.Throws<ArgumentException>(() => new PassengerMessage(5, 8, "Text.", local, VisibleUntil));
        Assert.Throws<ArgumentException>(() => new PassengerMessage(5, 8, "Text.", SentAt, local.AddHours(5)));
    }

    // US-4.2, andra kriteriet: meddelandet visas fram till, men inte med, tiden det gäller till.
    [Theory]
    [InlineData(0, true)]
    [InlineData(119, true)]
    [InlineData(120, false)]
    [InlineData(500, false)]
    public void IsVisibleAt_DependsOnTheTime(int minutesAfterSending, bool expected)
    {
        var message = Create("Butiken på däck 7 är stängd.");

        Assert.Equal(expected, message.IsVisibleAt(SentAt.AddMinutes(minutesAfterSending)));
    }

    // US-4.3: ett borttaget meddelande visas inte, inte ens när tiden det gäller till ligger framåt.
    [Fact]
    public void Remove_MessageIsNoLongerVisible()
    {
        var message = Create("Restaurangen stänger 21:00 ikväll.");
        Assert.True(message.IsVisibleAt(SentAt.AddMinutes(10)));

        message.Remove();

        Assert.True(message.Removed);
        Assert.False(message.IsVisibleAt(SentAt.AddMinutes(10)));
    }

    // Att ta bort två gånger är samma sak som att ta bort en gång.
    [Fact]
    public void Remove_Twice_IsStillRemoved()
    {
        var message = Create("Butiken är stängd.");

        message.Remove();
        message.Remove();

        Assert.True(message.Removed);
    }
}
