using Serviceloggen.Application.Metrics;

namespace Serviceloggen.UnitTests.Application.Metrics;

// Enhetstester för MetricsCalculator: de två mätvärdena från Del A:s tekniska plan.
// Uträkningen rör inte databasen, så testerna behöver bara listor och en bestämd klocka.
public class MetricsCalculatorTests
{
    // "Nu" i testerna för mätvärde 2.
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    // Hjälpmetoder: ett problem loggat en viss dag (mitt på dagen i UTC, långt från månadsskiften).
    private static MeasuredIssue Issue(int year, int month, int day, bool recurring = false) =>
        new(new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Utc), recurring);

    // En överlämning som lämnades så många minuter före "nu", och som kvitterades efter så många minuter (null = aldrig).
    private static MeasuredHandover Handover(int handedOverMinutesAgo, double? acknowledgedAfterMinutes)
    {
        var handedOverAt = Now.AddMinutes(-handedOverMinutesAgo);
        return new MeasuredHandover(handedOverAt, acknowledgedAfterMinutes is { } minutes ? handedOverAt.AddMinutes(minutes) : null);
    }

    // ---- Mätvärde 1: andel återkommande problem per månad ----

    // Del A: "antal problem med isRecurring = true, delat med alla problem, per månad".
    [Fact]
    public void RecurringPerMonth_CountsRecurringAndAllIssuesInTheMonth()
    {
        var issues = new[] { Issue(2026, 12, 1, recurring: true), Issue(2026, 12, 2), Issue(2026, 12, 3), Issue(2026, 12, 4) };

        var months = MetricsCalculator.RecurringPerMonth(issues);

        Assert.Equal(new[] { new MonthlyRecurrence(2026, 12, TotalIssues: 4, RecurringIssues: 1, Percent: 25) }, months);
    }

    // Varje månad räknas för sig, och den äldsta kommer först, även över ett årsskifte och oavsett ordningen på raderna.
    [Fact]
    public void RecurringPerMonth_OneRowPerMonth_OldestFirst()
    {
        var issues = new[]
        {
            Issue(2027, 1, 5, recurring: true),
            Issue(2026, 11, 20, recurring: true),
            Issue(2026, 12, 2),
            Issue(2026, 11, 21, recurring: true),
            Issue(2026, 11, 22),
        };

        var months = MetricsCalculator.RecurringPerMonth(issues);

        Assert.Equal(
            new[]
            {
                new MonthlyRecurrence(2026, 11, 3, 2, 67),
                new MonthlyRecurrence(2026, 12, 1, 0, 0),
                new MonthlyRecurrence(2027, 1, 1, 1, 100),
            },
            months);
    }

    // En månad utan problem får ingen rad. Den ska inte visas som 0 % återkommande.
    [Fact]
    public void RecurringPerMonth_MonthWithoutIssues_HasNoRow()
    {
        var issues = new[] { Issue(2026, 10, 5), Issue(2026, 12, 5) };

        var months = MetricsCalculator.RecurringPerMonth(issues);

        Assert.Equal(new[] { 10, 12 }, months.Select(month => month.Month));
    }

    // Inga problem alls ger en tom lista, inte ett fel.
    [Fact]
    public void RecurringPerMonth_NoIssues_IsEmpty()
    {
        Assert.Empty(MetricsCalculator.RecurringPerMonth(Array.Empty<MeasuredIssue>()));
    }

    // Månaden avgörs av svensk tid. 23:30 UTC den 30 november är 00:30 den 1 december i Sverige (vintertid, UTC+1).
    [Fact]
    public void RecurringPerMonth_JustAfterMidnightSwedishTime_BelongsToTheNewMonth()
    {
        var issues = new[] { new MeasuredIssue(new DateTime(2026, 11, 30, 23, 30, 0, DateTimeKind.Utc), IsRecurring: false) };

        var month = Assert.Single(MetricsCalculator.RecurringPerMonth(issues));

        Assert.Equal((2026, 12), (month.Year, month.Month));
    }

    // Samma sak på sommaren, då Sverige ligger två timmar före UTC: 22:30 UTC den 30 juni är 00:30 den 1 juli.
    // Och 21:30 UTC samma kväll är 23:30 i Sverige, alltså fortfarande juni.
    [Fact]
    public void RecurringPerMonth_SummerTime_UsesTwoHoursOffset()
    {
        var issues = new[]
        {
            new MeasuredIssue(new DateTime(2026, 6, 30, 21, 30, 0, DateTimeKind.Utc), IsRecurring: false),
            new MeasuredIssue(new DateTime(2026, 6, 30, 22, 30, 0, DateTimeKind.Utc), IsRecurring: false),
        };

        var months = MetricsCalculator.RecurringPerMonth(issues);

        Assert.Equal(new[] { 6, 7 }, months.Select(month => month.Month));
    }

    // Andelen avrundas till hela procent så som man gör för hand: 1 av 8 är 12,5 % och blir 13, 1 av 3 blir 33, 2 av 3 blir 67.
    [Theory]
    [InlineData(1, 8, 13)]
    [InlineData(1, 3, 33)]
    [InlineData(2, 3, 67)]
    [InlineData(0, 5, 0)]
    [InlineData(5, 5, 100)]
    public void RecurringPerMonth_RoundsToWholePercent(int recurring, int total, int expectedPercent)
    {
        var issues = Enumerable.Range(1, total).Select(day => Issue(2026, 12, day, recurring: day <= recurring));

        var month = Assert.Single(MetricsCalculator.RecurringPerMonth(issues));

        Assert.Equal(expectedPercent, month.Percent);
    }

    // ---- Mätvärde 2: andel överlämningar som kvitteras inom 30 minuter ----

    // Del A: "acknowledgedAt − handedOverAt per överlämning". Tre i tid av fyra ger 75 %.
    [Fact]
    public void AcknowledgedInTime_CountsThoseAcknowledgedWithinThirtyMinutes()
    {
        var handovers = new[] { Handover(600, 5), Handover(500, 12), Handover(400, 29), Handover(300, 95) };

        var result = MetricsCalculator.AcknowledgedInTime(handovers, Now);

        Assert.Equal(new HandoverPunctuality(Counted: 4, InTime: 3, Percent: 75, StillWithinTime: 0, TargetPercent: 90), result);
    }

    // Gränsen: exakt 30 minuter är i tid, en sekund till är för sent.
    [Theory]
    [InlineData(30.0, 1)]
    [InlineData(30.0 + 1.0 / 60, 0)]
    public void AcknowledgedInTime_ExactlyThirtyMinutesIsInTime(double acknowledgedAfterMinutes, int expectedInTime)
    {
        var result = MetricsCalculator.AcknowledgedInTime(new[] { Handover(600, acknowledgedAfterMinutes) }, Now);

        Assert.Equal(expectedInTime, result.InTime);
        Assert.Equal(1, result.Counted);
    }

    // En överlämning som aldrig kvitterades räknas som för sen när de 30 minuterna har gått.
    // Annars hade andelen kunnat bli 100 % av att ingen läser.
    [Fact]
    public void AcknowledgedInTime_NeverAcknowledgedAndTimeIsUp_CountsAsTooLate()
    {
        var handovers = new[] { Handover(600, 10), Handover(31, null) };

        var result = MetricsCalculator.AcknowledgedInTime(handovers, Now);

        Assert.Equal(2, result.Counted);
        Assert.Equal(1, result.InTime);
        Assert.Equal(50, result.Percent);
    }

    // En okvitterad överlämning som är yngre än 30 minuter kan fortfarande hinna. Den räknas inte alls än.
    [Fact]
    public void AcknowledgedInTime_NotAcknowledgedButStillWithinTime_IsNotCountedYet()
    {
        var handovers = new[] { Handover(600, 10), Handover(20, null) };

        var result = MetricsCalculator.AcknowledgedInTime(handovers, Now);

        Assert.Equal(1, result.Counted);
        Assert.Equal(1, result.StillWithinTime);
        Assert.Equal(100, result.Percent);
    }

    // En färsk överlämning som redan är kvitterad räknas direkt. Den behöver inte vänta ut de 30 minuterna.
    [Fact]
    public void AcknowledgedInTime_RecentButAlreadyAcknowledged_IsCounted()
    {
        var result = MetricsCalculator.AcknowledgedInTime(new[] { Handover(10, 4) }, Now);

        Assert.Equal(1, result.Counted);
        Assert.Equal(1, result.InTime);
        Assert.Equal(0, result.StillWithinTime);
    }

    // Inga överlämningar: andelen är null, inte 0. "0 av 0" är inte ett dåligt resultat, det är inget resultat.
    [Fact]
    public void AcknowledgedInTime_NoHandovers_HasNoPercent()
    {
        var result = MetricsCalculator.AcknowledgedInTime(Array.Empty<MeasuredHandover>(), Now);

        Assert.Equal(0, result.Counted);
        Assert.Null(result.Percent);
    }

    // Samma sak när den enda överlämningen fortfarande väntar: inget att räkna på än.
    [Fact]
    public void AcknowledgedInTime_OnlyPendingHandovers_HasNoPercent()
    {
        var result = MetricsCalculator.AcknowledgedInTime(new[] { Handover(5, null) }, Now);

        Assert.Null(result.Percent);
        Assert.Equal(1, result.StillWithinTime);
    }

    // Alla för sena ger 0 %, till skillnad från "inget att räkna på".
    [Fact]
    public void AcknowledgedInTime_AllTooLate_IsZeroPercent()
    {
        var result = MetricsCalculator.AcknowledgedInTime(new[] { Handover(600, 45), Handover(500, null) }, Now);

        Assert.Equal(0, result.Percent);
    }

    // Målet från Del A följer med i svaret, så att vyn och README visar samma tal.
    [Fact]
    public void AcknowledgedInTime_CarriesTheTargetFromThePlan()
    {
        var result = MetricsCalculator.AcknowledgedInTime(Array.Empty<MeasuredHandover>(), Now);

        Assert.Equal(90, result.TargetPercent);
        Assert.Equal(TimeSpan.FromMinutes(30), MetricsCalculator.AcknowledgeTarget);
    }
}
