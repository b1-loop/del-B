namespace Serviceloggen.Application.Patterns;

// Mönstren för en rutt under en period, så som mönstervyn visar dem (US-3.2, wireframe V6).
// En läsmodell: en färdig sammanställning som räknas fram av PatternService. Den har inga regler och sparas aldrig.
public record RoutePatterns(
    // Ruttens id och namn, t.ex. "Göteborg–Frederikshavn". Namnet visas i rubriken.
    int RouteId,
    string RouteName,
    // Alla arbetsplatser på rutten, till filtret "Plats". Listan är densamma oavsett vilket filter som är valt.
    IReadOnlyList<RouteWorkplace> Workplaces,
    // Hur många problem som loggades under perioden, efter filtret. Noll betyder det tomma läget.
    int TotalIssues,
    // Antal problem per kategori, flest först. Kategorier utan problem under perioden är inte med.
    IReadOnlyList<CategoryCount> PerCategory,
    // Platserna som har loggats flest gånger under perioden, flest först. Bara platser som har loggats minst två gånger.
    IReadOnlyList<RecurringLocation> MostRecurring);

// En arbetsplats på rutten: det filtret behöver för att visa ett namn och skicka tillbaka ett id.
public record RouteWorkplace(int Id, string Name);

// En stapel i "Per kategori": kategorins namn och hur många problem som loggades i den.
public record CategoryCount(string CategoryName, int Count);

// En rad i "Mest återkommande": en plats i en kategori på en arbetsplats, och hur många gånger den har loggats.
public record RecurringLocation(
    // Platsen så som den skrevs senast, t.ex. "Hytt 7312".
    string Location,
    string CategoryName,
    // Arbetsplatsen som platsen finns på. Samma hyttnummer på två fartyg är två olika platser.
    int WorkplaceId,
    string WorkplaceName,
    // Antalet problem på platsen under perioden.
    int Count);
