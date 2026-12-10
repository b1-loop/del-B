namespace Serviceloggen.Api.Contracts;

// Hjälp för datum som kommer in i adressens frågedel, t.ex. "?from=2026-11-10".
// Sökningen i arkivet och mönstervyn tar båda emot en period på det sättet, så regeln finns på ett ställe.
public static class QueryDates
{
    // Gör om ett datum ur adressen till en tid som uttryckligen är i UTC, vilket PostgreSQL kräver.
    // Ett datum utan tidszon, som "2025-12-10", saknar uppgift om vilken klocka det gäller (Kind är Unspecified).
    // Det tolkas som UTC, eftersom API:t räknar all tid i UTC. Ett datum med tidszon räknas om till UTC.
    public static DateTime? ToUtc(DateTime? value)
    {
        if (value is null)
        {
            return null;
        }

        return value.Value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)
            : value.Value.ToUniversalTime();
    }
}
