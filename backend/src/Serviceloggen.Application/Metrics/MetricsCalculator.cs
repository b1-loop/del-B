namespace Serviceloggen.Application.Metrics;

// Räknar fram de två mätvärdena från Del A:s tekniska plan.
// Klassen är statisk: den har inget eget tillstånd och rör inte databasen. Samma rader in ger alltid samma svar ut,
// och därför går reglerna att testa utan något annat än listor.
public static class MetricsCalculator
{
    // Mätvärde 2: en överlämning ska kvitteras inom så här lång tid för att räknas som "i tid".
    public static readonly TimeSpan AcknowledgeTarget = TimeSpan.FromMinutes(30);

    // Mätvärde 2: målet från Del A, minst 90 % i tid.
    public const int HandoverTargetPercent = 90;

    // Månaderna räknas i svensk tid. Ett problem som loggas 00:30 den 1 december i Sverige hör till december,
    // fast klockan i UTC (som databasen sparar) då fortfarande är 23:30 den 30 november.
    private static readonly TimeZoneInfo SwedishTime = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

    // Mätvärde 1: andelen återkommande problem per månad, äldsta månaden först.
    // Månader utan problem är inte med i listan.
    public static IReadOnlyList<MonthlyRecurrence> RecurringPerMonth(IEnumerable<MeasuredIssue> issues)
    {
        return issues
            // GroupBy lägger problemen i högar, en per år och månad i svensk tid.
            .GroupBy(issue =>
            {
                var local = TimeZoneInfo.ConvertTimeFromUtc(issue.CreatedAtUtc, SwedishTime);
                return (local.Year, local.Month);
            })
            .OrderBy(month => month.Key.Year)
            .ThenBy(month => month.Key.Month)
            .Select(month =>
            {
                var total = month.Count();
                var recurring = month.Count(issue => issue.IsRecurring);
                return new MonthlyRecurrence(month.Key.Year, month.Key.Month, total, recurring, Percent(recurring, total));
            })
            .ToList();
    }

    // Mätvärde 2: andelen överlämningar som kvitterades inom 30 minuter.
    // "utcNow" är tiden just nu. Den behövs för att avgöra om en okvitterad överlämning fortfarande kan hinna.
    public static HandoverPunctuality AcknowledgedInTime(IEnumerable<MeasuredHandover> handovers, DateTime utcNow)
    {
        var inTime = 0;
        var tooLate = 0;
        var stillWithinTime = 0;

        foreach (var handover in handovers)
        {
            if (handover.AcknowledgedAtUtc is { } acknowledgedAt)
            {
                // Kvitterad: tiden mellan överlämning och kvittering avgör. Exakt 30 minuter räknas som i tid.
                if (acknowledgedAt - handover.HandedOverAtUtc <= AcknowledgeTarget)
                {
                    inTime++;
                }
                else
                {
                    tooLate++;
                }
            }
            else if (utcNow - handover.HandedOverAtUtc <= AcknowledgeTarget)
            {
                // Inte kvitterad, men de 30 minuterna har inte gått. Den kan fortfarande hinna och räknas inte än.
                stillWithinTime++;
            }
            else
            {
                // Inte kvitterad och tiden har gått ut. Den räknas som för sen.
                // Annars hade andelen kunnat bli 100 % av att ingen läser sina överlämningar.
                tooLate++;
            }
        }

        var counted = inTime + tooLate;

        // Utan något att räkna på finns ingen andel. Null i stället för 0, så att det inte ser ut som ett dåligt resultat.
        int? percent = counted == 0 ? null : Percent(inTime, counted);

        return new HandoverPunctuality(counted, inTime, percent, stillWithinTime, HandoverTargetPercent);
    }

    // En andel i hela procent. 100.0 (med decimal) gör att divisionen inte kapar decimalerna,
    // och AwayFromZero avrundar 12,5 till 13, som man gör för hand. "whole" får inte vara noll.
    private static int Percent(int part, int whole)
    {
        return (int)Math.Round(100.0 * part / whole, MidpointRounding.AwayFromZero);
    }
}
