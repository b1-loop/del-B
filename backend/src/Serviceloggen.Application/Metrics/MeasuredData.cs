namespace Serviceloggen.Application.Metrics;

// Det som mätvärdena räknas på: rader ur databasen med bara de uppgifter som uträkningen behöver.
// MetricsCalculator får listor av dem. De går inte ut ur API:t.

// Ett loggat problem: när det loggades och om det märktes som återkommande (mätvärde 1).
public record MeasuredIssue(DateTime CreatedAtUtc, bool IsRecurring);

// En överlämning: när den lämnades och när den kvitterades (mätvärde 2).
// AcknowledgedAtUtc är null så länge ingen har kvitterat.
public record MeasuredHandover(DateTime HandedOverAtUtc, DateTime? AcknowledgedAtUtc);
