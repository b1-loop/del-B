using Serviceloggen.Application.Handovers;
using Serviceloggen.Application.Metrics;

namespace Serviceloggen.UnitTests.Application.Handovers;

// Enhetstester för regeln bakom påminnelsen om en okvitterad överlämning (US-2.3).
// Kriteriet: "Givet en överlämning som inte är kvitterad efter 30 minuter, när jag är inloggad, så ser jag en påminnelse."
public class HandoverReminderTests
{
    private static readonly DateTime HandedOverAt = new(2026, 12, 10, 17, 0, 0, DateTimeKind.Utc);

    // Gränsen går vid 30 minuter. Exakt 30 minuter är i tid, en sekund senare är försenat.
    [Theory]
    [InlineData(0, false)]
    [InlineData(10 * 60, false)]
    [InlineData(30 * 60 - 1, false)]
    [InlineData(30 * 60, false)]
    [InlineData(30 * 60 + 1, true)]
    [InlineData(2 * 60 * 60, true)]
    public void IsOverdue_NotAcknowledged_DependsOnTheTimeThatHasPassed(int secondsSinceHandover, bool expected)
    {
        var now = HandedOverAt.AddSeconds(secondsSinceHandover);

        Assert.Equal(expected, HandoverReminder.IsOverdue(HandedOverAt, acknowledgedAtUtc: null, now));
    }

    // En kvitterad överlämning är aldrig försenad, varken om den kvitterades i tid eller för sent.
    [Theory]
    [InlineData(5)]
    [InlineData(95)]
    public void IsOverdue_Acknowledged_IsNeverOverdue(int minutesUntilAcknowledged)
    {
        var acknowledgedAt = HandedOverAt.AddMinutes(minutesUntilAcknowledged);
        var muchLater = HandedOverAt.AddDays(3);

        Assert.False(HandoverReminder.IsOverdue(HandedOverAt, acknowledgedAt, muchLater));
    }

    // Går serverns klocka fel så att överlämningen ser ut att ligga i framtiden blir det ingen påminnelse.
    [Fact]
    public void IsOverdue_HandoverInTheFuture_IsNotOverdue()
    {
        Assert.False(HandoverReminder.IsOverdue(HandedOverAt, acknowledgedAtUtc: null, HandedOverAt.AddMinutes(-5)));
    }

    // Påminnelsen och mätvärdet delar gräns. Testet håller fast att gränsen är 30 minuter,
    // så att en ändring av konstanten inte går obemärkt förbi.
    [Fact]
    public void TheLimit_IsTheSameThirtyMinutesAsTheMetricUses()
    {
        Assert.Equal(TimeSpan.FromMinutes(30), MetricsCalculator.AcknowledgeTarget);
    }
}
