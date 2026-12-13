namespace Serviceloggen.Application.Metrics;

// Resultatet av mätvärdena från Del A:s tekniska plan. Läsmodeller: färdiga sammanställningar
// som räknas fram av MetricsCalculator. De har inga regler och sparas aldrig.

// Båda mätvärdena för en rutt. Det här är svaret från MetricsService och det som API:t lämnar ut.
public record RouteMetrics(
    // Ruttens id och namn, t.ex. "Göteborg–Frederikshavn". Namnet visas i rubriken.
    int RouteId,
    string RouteName,
    // Mätvärde 1: en rad per månad som har problem, äldsta månaden först.
    IReadOnlyList<MonthlyRecurrence> RecurringPerMonth,
    // Mätvärde 2: överlämningarna på hela rutten, sedan start.
    HandoverPunctuality Handovers);

// Mätvärde 1 för en månad: hur stor andel av månadens problem som var återkommande.
// En månad utan problem får ingen rad. Den ska inte se ut som "0 % återkommande".
public record MonthlyRecurrence(
    // Året och månaden (1–12) i svensk tid, räknat efter när problemen loggades.
    int Year,
    int Month,
    // Alla problem som loggades under månaden. Alltid minst ett.
    int TotalIssues,
    // Så många av dem var märkta som återkommande.
    int RecurringIssues,
    // RecurringIssues delat med TotalIssues, i hela procent.
    int Percent);

// Mätvärde 2: hur stor andel av överlämningarna som kvitterades inom 30 minuter.
public record HandoverPunctuality(
    // Överlämningarna som räknas: alla som är kvitterade eller som har haft sina 30 minuter på sig.
    int Counted,
    // Så många av dem kvitterades inom 30 minuter.
    int InTime,
    // InTime delat med Counted, i hela procent. Null när det inte finns något att räkna på,
    // eftersom "0 av 0" inte är samma sak som 0 %.
    int? Percent,
    // Överlämningar som är yngre än 30 minuter och ännu inte kvitterade. De kan fortfarande hinna
    // och räknas därför inte alls.
    int StillWithinTime,
    // Målet från Del A: minst så här många procent ska kvitteras i tid.
    int TargetPercent);
