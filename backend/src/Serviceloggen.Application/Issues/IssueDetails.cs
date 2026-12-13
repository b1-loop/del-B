using System.Text.Json.Serialization;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Issues;

// Ett enskilt problem med sin historik, så som detaljvyn visar det (wireframe V4).
// Det här är en läsmodell, precis som OpenIssueItem: en färdig sammanställning från flera tabeller
// (problem, arbetsplats, kategori, användare och händelser). Den har inga regler och sparas aldrig.
// Listan över öppna problem har bara det ett kort behöver. Här finns också beskrivningen och historiken.
public record IssueDetails(
    // Problemets id.
    int Id,
    // Arbetsplatsen som problemet hör till. Det är det här värdet som avgör vem som får läsa problemet (MB-3).
    int WorkplaceId,
    // Arbetsplatsens namn, t.ex. "M/S Nordvåg". Visas i rubriken.
    string WorkplaceName,
    // Var problemet finns, t.ex. "Hytt 7312".
    string Location,
    // Kategorins id. Behövs för att räkna hur många gånger samma kategori och plats har loggats (US-3.1).
    int CategoryId,
    // Kategorins namn, t.ex. "Hytt".
    string CategoryName,
    // Beskrivningen som den som loggade skrev.
    string Description,
    // Öppen, Åtgärdad eller Kan inte åtgärdas ombord.
    IssueStatus Status,
    // Låg, Medel eller Hög (S3).
    IssueSeverity Severity,
    // Sant om problemet är återkommande (KF-6).
    bool IsRecurring,
    // Namnet på den som loggade.
    string CreatedByName,
    // När problemet loggades, i UTC.
    DateTime CreatedAt,
    // Problemets versionsnummer just nu. Den som stänger problemet skickar tillbaka numret,
    // så att API:t kan se om någon annan har ändrat problemet under tiden (US-1.6, fjärde kriteriet).
    int Version,
    // Historiken, äldst först: först "loggade", sedan kommentarer och till sist en eventuell stängning.
    IReadOnlyList<IssueHistoryItem> History,
    // Hur många gånger samma kategori och plats har loggats på arbetsplatsen under de 30 dagarna
    // fram till att det här problemet loggades, det här problemet inräknat (US-3.1, KF-6).
    // Värdet sparas inte i databasen. IssueService räknar fram det för återkommande problem.
    // "= 1" är ett förvalt värde: ett problem som inte är återkommande har loggats en gång, sig självt.
    int TimesLogged = 1,
    // Sant om den som frågar får rätta problemet just nu (US-1.8). Appen visar knappen "Rätta" bara då.
    // Värdet sparas inte i databasen. IssueService räknar fram det med samma regel som PUT /api/issues/{id} använder.
    // Det är en hjälp för appen och inget skydd: API:t kontrollerar behörigheten igen när rättningen skickas (MB-7).
    bool CanCorrect = false,
    // Id för den som loggade. IssueService behöver det för regeln "sitt eget problem" (US-1.8).
    // [JsonIgnore] gör att värdet inte följer med i svaret från API:t: appen behöver namnet, inte id-numret.
    [property: JsonIgnore] int CreatedById = 0);

// En rad i historiken: vem som gjorde vad och när, t.ex. "19:40 Ida: tekniker kallad".
public record IssueHistoryItem(
    // Skapad, Kommentar, Stängd eller Rättad.
    IssueEventType Type,
    // Statusen som problemet fick genom händelsen. Saknas för en vanlig kommentar.
    IssueStatus? ToStatus,
    // Kommentaren. Saknas för händelsen "Skapad".
    string? Comment,
    // Namnet på den som gjorde händelsen.
    string UserName,
    // När det hände, i UTC.
    DateTime At,
    // Det som stod förut, för en rättning (US-1.8, MB-7). Bara de fält som ändrades har ett värde.
    // Kategorin visas med sitt namn, eftersom ett id-nummer inte säger användaren något.
    string? PreviousCategoryName = null,
    string? PreviousLocation = null,
    IssueSeverity? PreviousSeverity = null,
    string? PreviousDescription = null);
