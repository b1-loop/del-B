using Serviceloggen.Application.Issues;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för att hämta problem. Application säger här vad den behöver,
// och implementationen (IssueRepository) ligger i Infrastructure.
// Gränssnittet har bara de metoder som används. Fler läggs till när en story behöver dem.
public interface IIssueRepository
{
    // Hämtar de öppna problemen på en arbetsplats, återkommande först och sedan äldst först (US-1.4).
    // Stängda problem är aldrig med. Finns inga öppna problem blir listan tom, inte null.
    // Metoden kontrollerar inte vem som frågar. Det gör användningsfallet innan den anropas (US-5.2).
    // IReadOnlyList betyder att den som får listan kan läsa den men inte lägga till eller ta bort rader.
    Task<IReadOnlyList<OpenIssueItem>> GetOpenByWorkplaceAsync(int workplaceId);

    // Hämtar ett problem med sin historik, äldsta händelsen först (wireframe V4).
    // Både öppna och stängda problem går att hämta, eftersom inget raderas (KF-4).
    // Svaret är null om det inte finns något problem med det id:t. "?" efter typen säger just det.
    // Metoden kontrollerar inte vem som frågar. Det gör användningsfallet innan svaret lämnas ut (MB-3).
    Task<IssueDetails?> GetDetailsAsync(int issueId);

    // Hämtar platserna för de problem som har loggats på arbetsplatsen i en viss kategori sedan en viss tidpunkt (KF-6).
    // Både öppna och stängda problem är med. Svaret är platserna så som de skrevs, t.ex. "Hytt 7312" och "hytt  7312".
    // Att avgöra om någon av dem är samma plats som en ny är en regel i domänen och görs av den som anropar.
    Task<IReadOnlyList<string>> GetLocationsLoggedSinceAsync(int workplaceId, int categoryId, DateTime sinceUtc);

    // Hämtar platserna för de problem som har loggats på arbetsplatsen i en viss kategori mellan två tidpunkter,
    // båda gränserna inräknade (US-3.1). Både öppna och stängda problem är med.
    // Används för att räkna hur många gånger ett återkommande problem har loggats. Skillnaden mot metoden ovan
    // är den övre gränsen: utan den hade problem som loggades senare räknats in i ett äldre problems antal.
    Task<IReadOnlyList<string>> GetLocationsLoggedBetweenAsync(int workplaceId, int categoryId, DateTime fromUtc, DateTime toUtc);

    // Hämtar de öppna problemen på arbetsplatsen i en viss kategori, äldst först (US-1.3).
    // De är kandidaterna till dubblettvarningen. Stängda problem är aldrig med: de hör till regeln om
    // återkommande problem, som är en annan. Om någon av kandidaterna är på samma plats som ett nytt problem
    // avgörs av domänen, hos den som anropar, på samma sätt som för GetLocationsLoggedSinceAsync.
    // Hämtar platserna för andra problem på arbetsplatsen i kategorin som loggades mellan två tidpunkter.
    // Problemet med exceptIssueId räknas inte med. Frågan används när ett problem har rättats och det ska
    // räknas om ifall det är återkommande (US-1.8): problemet finns redan i databasen och får inte hitta sig självt.
    Task<IReadOnlyList<string>> GetOtherLocationsLoggedBetweenAsync(int workplaceId, int categoryId, DateTime fromUtc, DateTime toUtc, int exceptIssueId);

    Task<IReadOnlyList<OpenIssueItem>> GetOpenInCategoryAsync(int workplaceId, int categoryId);

    // Söker bland de stängda problemen på en arbetsplats, senast stängda först (US-3.3).
    // "words" är sökorden. Ett problem är en träff om varje ord finns i platsen eller i kategorins namn,
    // utan hänsyn till stora och små bokstäver. En tom lista ger alla stängda problem.
    // "closedFromUtc" begränsar till problem som stängdes vid eller efter den tiden. null betyder ingen gräns.
    // "limit" är det högsta antalet träffar som lämnas tillbaka.
    // Metoden kontrollerar inte vem som frågar. Det gör användningsfallet innan den anropas (MB-3).
    Task<IReadOnlyList<ClosedIssueItem>> SearchClosedAsync(int workplaceId, IReadOnlyList<string> words, DateTime? closedFromUtc, int limit);

    // Sparar ett nytt problem tillsammans med dess historik (US-1.1).
    // Efter anropet har problemet fått sitt id från databasen, så den som anropar kan läsa issue.Id.
    // Här tas en entitet emot och inte en läsmodell: det är entiteten som har kontrollerat reglerna.
    // Metoden kontrollerar inte vem som sparar. Det gör användningsfallet innan den anropas (MB-3).
    Task AddAsync(Issue issue);

    // Hämtar ett problem som entitet, för att kunna ändra det: kommentera (US-1.5) eller stänga (US-1.6).
    // Till skillnad från GetDetailsAsync är svaret själva entiteten med sina regler, inte en läsmodell för visning.
    // Svaret är null om problemet inte finns.
    Task<Issue?> GetByIdAsync(int issueId);

    // Sparar det som har ändrats på problem som har hämtats med GetByIdAsync.
    // Ingenting når databasen förrän den här metoden har anropats.
    Task SaveChangesAsync();
}
