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
    // De vanligaste återkommande problemen, med en egen lista för varje arbetsplats (S4).
    // En lagning beställs för ett visst fartyg, så en gemensam lista för rutten hade visat att något återkommer men inte var.
    // Alla ruttens arbetsplatser är med, också de som inte har några återkommande problem. De har en tom lista.
    // Är filtret satt till en arbetsplats är bara den med. Ordningen är densamma som i Workplaces: fartyg före terminaler.
    IReadOnlyList<WorkplaceRecurring> RecurringPerWorkplace);

// En arbetsplats med sina vanligaste återkommande problem under perioden, flest först och högst fem (S4).
public record WorkplaceRecurring(int WorkplaceId, string WorkplaceName, IReadOnlyList<RecurringLocation> Locations);

// En arbetsplats på rutten: det filtret behöver för att visa ett namn och skicka tillbaka ett id.
public record RouteWorkplace(int Id, string Name);

// En stapel i "Per kategori": kategorins namn och hur många problem som loggades i den.
public record CategoryCount(string CategoryName, int Count);

// En rad i en arbetsplats lista: en plats i en kategori, och hur många gånger den har loggats.
// Arbetsplatsen står inte här. Raden ligger i sin arbetsplats lista, så samma hyttnummer på två fartyg
// blir två rader i två olika listor.
public record RecurringLocation(
    // Platsen så som den skrevs senast, t.ex. "Hytt 7312".
    string Location,
    string CategoryName,
    // Antalet problem på platsen under perioden.
    int Count);
