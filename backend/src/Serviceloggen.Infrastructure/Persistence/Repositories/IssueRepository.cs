using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Issues;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Infrastructure.Persistence.Repositories;

// Hämtar problem ur databasen med EF Core. Uppfyller kontraktet IIssueRepository från Application.
// Klassen ligger i Infrastructure, eftersom det är det enda lagret som får känna till EF Core.
public class IssueRepository : IIssueRepository
{
    private readonly AppDbContext _db;

    public IssueRepository(AppDbContext db)
    {
        _db = db;
    }

    // Hämtar de öppna problemen på en arbetsplats som färdiga rader till listan (US-1.4).
    // Hela frågan körs i databasen som en enda SQL-fråga. Inga entiteter läses upp,
    // bara de sju värden som OpenIssueItem består av.
    public async Task<IReadOnlyList<OpenIssueItem>> GetOpenByWorkplaceAsync(int workplaceId)
    {
        var query =
            from issue in _db.Issues
            // "join" slår upp kategorin och användaren med hjälp av problemets id-nummer,
            // så att vi får namnen i stället för siffrorna.
            join category in _db.Categories on issue.CategoryId equals category.Id
            join createdBy in _db.Users on issue.CreatedById equals createdBy.Id
            // Bara den här arbetsplatsen, och bara öppna problem. Stängda hör till arkivet.
            // De här två kolumnerna har ett gemensamt index (se IssueConfiguration), så sökningen är snabb.
            where issue.WorkplaceId == workplaceId && issue.Status == IssueStatus.Open
            // Ordningen har tre steg (US-1.4):
            //   1. Hög svårighetsgrad överst (S8). Jämförelsen ger sant eller falskt,
            //      och "descending" behövs eftersom falskt sorteras före sant.
            //      Bara Hög lyfts upp. Medel går inte före Låg, för det säger kravet inget om.
            //   2. Återkommande före övriga (KF-6).
            //   3. Äldst först, så att det som har väntat längst hamnar högst upp.
            //      Id är sista nyckeln, så att ordningen är bestämd även när två har samma tid.
            orderby issue.Severity == IssueSeverity.High descending, issue.IsRecurring descending, issue.CreatedAt, issue.Id
            // Projektionen: plocka ihop en rad till listan ur de tre tabellerna.
            select new OpenIssueItem(
                issue.Id,
                issue.Location,
                category.Name,
                createdBy.Name,
                issue.CreatedAt,
                issue.IsRecurring,
                issue.Severity);

        // Först här skickas frågan till databasen. Raderna ovanför beskriver bara vad vi vill ha.
        return await query.ToListAsync();
    }

    // Hämtar de öppna problemen på arbetsplatsen i en viss kategori, äldst först (US-1.3).
    // Frågan är densamma som i GetOpenByWorkplaceAsync, med ett villkor till: kategorin.
    // Platsen jämförs inte här. "Hytt 7312" och "hytt  7312" är samma plats enligt en regel i domänen,
    // och den regeln ska finnas på ett ställe, inte en gång i C# och en gång i SQL.
    public async Task<IReadOnlyList<OpenIssueItem>> GetOpenInCategoryAsync(int workplaceId, int categoryId)
    {
        var query =
            from issue in _db.Issues
            join category in _db.Categories on issue.CategoryId equals category.Id
            join createdBy in _db.Users on issue.CreatedById equals createdBy.Id
            where issue.WorkplaceId == workplaceId
                && issue.Status == IssueStatus.Open
                && issue.CategoryId == categoryId
            // Äldst först, och id som andra nyckel så att ordningen är bestämd även när två har samma tid.
            // Finns flera öppna på samma plats är det då alltid det första som visas i varningen.
            orderby issue.CreatedAt, issue.Id
            select new OpenIssueItem(
                issue.Id,
                issue.Location,
                category.Name,
                createdBy.Name,
                issue.CreatedAt,
                issue.IsRecurring,
                issue.Severity);

        return await query.ToListAsync();
    }

    // Söker bland de stängda problemen på en arbetsplats, senast stängda först (US-3.3).
    // Frågan byggs i steg: först grunden, sedan ett villkor till för perioden och ett för varje sökord.
    // Ingenting skickas till databasen förrän ToListAsync anropas längst ner, och då som en enda SQL-fråga.
    public async Task<IReadOnlyList<ClosedIssueItem>> SearchClosedAsync(int workplaceId, IReadOnlyList<string> words, DateTime? closedFromUtc, int limit)
    {
        // Grunden: arbetsplatsens problem som inte är öppna, med kategorin och den som stängde.
        // "new { ... }" håller ihop de tre raderna medan fler villkor läggs till.
        var query =
            from issue in _db.Issues
            join category in _db.Categories on issue.CategoryId equals category.Id
            join closedBy in _db.Users on issue.ClosedById equals closedBy.Id
            where issue.WorkplaceId == workplaceId && issue.Status != IssueStatus.Open
            select new { issue, category, closedBy };

        // Perioden: bara problem som stängdes vid eller efter tiden. Utan tid gäller ingen gräns ("Allt").
        if (closedFromUtc is not null)
        {
            query = query.Where(row => row.issue.ClosedAt >= closedFromUtc);
        }

        // Varje sökord ger ett villkor till: ordet ska finnas i platsen eller i kategorins namn.
        // ILIKE är PostgreSQL:s jämförelse utan hänsyn till stora och små bokstäver, och % betyder "vad som helst".
        // "%7312%" matchar alltså alla texter som innehåller 7312.
        foreach (var word in words)
        {
            var pattern = $"%{EscapeLike(word)}%";

            query = query.Where(row =>
                EF.Functions.ILike(row.issue.Location, pattern, LikeEscape)
                || EF.Functions.ILike(row.category.Name, pattern, LikeEscape));
        }

        // Sökordet skickas som en parameter och klistras aldrig in i SQL-texten.
        // Det går därför inte att smyga in egen SQL genom sökfältet.
        return await query
            // Senast stängda först, och id som andra nyckel så att ordningen är bestämd även vid samma tid.
            .OrderByDescending(row => row.issue.ClosedAt)
            .ThenByDescending(row => row.issue.Id)
            // Take blir LIMIT i SQL: databasen lämnar högst så här många rader.
            .Take(limit)
            .Select(row => new ClosedIssueItem(
                row.issue.Id,
                row.issue.Location,
                row.category.Name,
                row.issue.Status,
                // Utropstecknet: ett stängt problem har alltid en stängningstid, fast kolumnen tillåter null.
                row.issue.ClosedAt!.Value,
                row.closedBy.Name,
                // Stängningskommentaren står i historiken, på händelsen "Closed". Ett problem stängs bara en gång.
                row.issue.Events
                    .Where(issueEvent => issueEvent.Type == IssueEventType.Closed)
                    .Select(issueEvent => issueEvent.Comment)
                    .FirstOrDefault() ?? string.Empty))
            .ToListAsync();
    }

    // Tecknet som i ett ILIKE-mönster betyder "nästa tecken är ett vanligt tecken".
    private const string LikeEscape = "\\";

    // I ett ILIKE-mönster betyder % "vad som helst" och _ "ett tecken, vilket som helst".
    // Den som söker på "50%" menar procenttecknet. Därför får de tecknen, och escape-tecknet självt,
    // ett escape-tecken framför sig, så att de jämförs som de står.
    private static string EscapeLike(string word)
    {
        return word.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
    }

    // Hämtar ett problem med sin historik (wireframe V4). Svarar null om problemet inte finns.
    // Det görs med två frågor: först problemet självt, sedan dess händelser.
    // En enda fråga hade gett en rad per händelse, med problemets uppgifter upprepade på varje rad.
    public async Task<IssueDetails?> GetDetailsAsync(int issueId)
    {
        // Fråga 1: problemet, med namnen på arbetsplatsen, kategorin och den som loggade.
        // "new { ... }" skapar en anonym typ: en tillfällig behållare som bara finns i den här metoden.
        var head = await (
            from issue in _db.Issues
            join workplace in _db.Workplaces on issue.WorkplaceId equals workplace.Id
            join category in _db.Categories on issue.CategoryId equals category.Id
            join createdBy in _db.Users on issue.CreatedById equals createdBy.Id
            where issue.Id == issueId
            select new
            {
                issue.Id,
                issue.WorkplaceId,
                WorkplaceName = workplace.Name,
                issue.Location,
                issue.CategoryId,
                CategoryName = category.Name,
                issue.Description,
                issue.Status,
                issue.Severity,
                issue.IsRecurring,
                CreatedByName = createdBy.Name,
                issue.CreatedAt,
                issue.Version,
                issue.CreatedById,
            })
            // Id är unikt, så det finns en rad eller ingen. Finns ingen blir svaret null.
            .SingleOrDefaultAsync();

        if (head is null)
        {
            return null;
        }

        // Fråga 2: historiken. Händelserna nås genom sitt problem (issue.Events), som överallt annars.
        // Den andra "from"-raden betyder "för varje händelse på det här problemet".
        var history = await (
            from issue in _db.Issues
            where issue.Id == issueId
            from issueEvent in issue.Events
            // Slår upp namnet på den som gjorde händelsen.
            join user in _db.Users on issueEvent.UserId equals user.Id
            // Äldst först. Händelsens id avgör ordningen om två händelser har exakt samma tid.
            orderby issueEvent.At, issueEvent.Id
            select new IssueHistoryItem(
                issueEvent.Type,
                issueEvent.ToStatus,
                issueEvent.Comment,
                user.Name,
                issueEvent.At,
                // Namnet på kategorin som stod före en rättning (US-1.8). Det blir en liten fråga inuti frågan:
                // "namnet på kategorin med det här id:t". Finns inget tidigare id blir svaret null.
                _db.Categories
                    .Where(category => category.Id == issueEvent.PreviousCategoryId)
                    .Select(category => category.Name)
                    .FirstOrDefault(),
                issueEvent.PreviousLocation,
                issueEvent.PreviousSeverity,
                issueEvent.PreviousDescription))
            .ToListAsync();

        // Sätter ihop de två svaren till läsmodellen.
        return new IssueDetails(
            head.Id,
            head.WorkplaceId,
            head.WorkplaceName,
            head.Location,
            head.CategoryId,
            head.CategoryName,
            head.Description,
            head.Status,
            head.Severity,
            head.IsRecurring,
            head.CreatedByName,
            head.CreatedAt,
            head.Version,
            history,
            // "CreatedById:" namnger parametern, eftersom de två förvalda före den hoppas över.
            CreatedById: head.CreatedById);
    }

    // Hämtar platserna för problem på arbetsplatsen i kategorin som har loggats sedan en viss tidpunkt (KF-6).
    // Frågan väljer bara ut kolumnen Location, så det som hämtas är en kort lista med texter och inga hela problem.
    // Statusen är inget villkor: ett problem räknas oavsett om det är öppet eller stängt (beslut 41).
    public async Task<IReadOnlyList<string>> GetLocationsLoggedSinceAsync(int workplaceId, int categoryId, DateTime sinceUtc)
    {
        return await _db.Issues
            .Where(issue => issue.WorkplaceId == workplaceId
                && issue.CategoryId == categoryId
                && issue.CreatedAt >= sinceUtc)
            .Select(issue => issue.Location)
            .ToListAsync();
    }

    // Hämtar platserna för problem på arbetsplatsen i kategorin som loggades mellan två tidpunkter (US-3.1).
    // Båda gränserna är inräknade, och statusen är inget villkor, precis som i metoden ovanför.
    public async Task<IReadOnlyList<string>> GetLocationsLoggedBetweenAsync(int workplaceId, int categoryId, DateTime fromUtc, DateTime toUtc)
    {
        return await _db.Issues
            .Where(issue => issue.WorkplaceId == workplaceId
                && issue.CategoryId == categoryId
                && issue.CreatedAt >= fromUtc
                && issue.CreatedAt <= toUtc)
            .Select(issue => issue.Location)
            .ToListAsync();
    }

    // Hämtar platserna för andra problem på arbetsplatsen i kategorin som loggades mellan två tidpunkter (US-1.8).
    // Samma fråga som ovanför, med ett villkor till: problemet som har rättats räknas inte med.
    // Utan det villkoret hade problemet hittat sin egen rad i databasen och märkt sig självt som återkommande.
    public async Task<IReadOnlyList<string>> GetOtherLocationsLoggedBetweenAsync(int workplaceId, int categoryId, DateTime fromUtc, DateTime toUtc, int exceptIssueId)
    {
        return await _db.Issues
            .Where(issue => issue.WorkplaceId == workplaceId
                && issue.CategoryId == categoryId
                && issue.CreatedAt >= fromUtc
                && issue.CreatedAt <= toUtc
                && issue.Id != exceptIssueId)
            .Select(issue => issue.Location)
            .ToListAsync();
    }

    // Sparar ett nytt problem (US-1.1).
    public async Task AddAsync(Issue issue)
    {
        // Add lägger bara problemet i kön av ändringar. Ingenting har skickats till databasen än.
        // Händelsen "Skapad" i problemets historik följer med av sig själv, eftersom den hänger på problemet.
        _db.Issues.Add(issue);

        // Här skickas ändringarna, i en transaktion: problemet och dess historikrad sparas båda eller ingen.
        // Efteråt har EF Core fyllt i issue.Id med numret som databasen delade ut.
        await _db.SaveChangesAsync();
    }

    // Hämtar ett problem som entitet, för att kunna ändra det (US-1.5, US-1.6).
    // Här används inte AsNoTracking, till skillnad från frågorna som bara läser. EF Core kommer då ihåg
    // hur problemet såg ut när det hämtades (ändringsspårning) och kan se vad som har ändrats när det ska sparas.
    // Historiken hämtas inte med. En ny händelse som läggs till sparas ändå, och de gamla rörs inte.
    public async Task<Issue?> GetByIdAsync(int issueId)
    {
        return await _db.Issues.SingleOrDefaultAsync(issue => issue.Id == issueId);
    }

    // Skickar ändringarna på de hämtade problemen till databasen, i en transaktion.
    // EF Core jämför med hur problemen såg ut när de hämtades och sparar bara skillnaden,
    // t.ex. en ny rad i historiken.
    // Kolumnen Version är en samtidighetsmarkör. Har någon annan ändrat problemet sedan det hämtades
    // kastar EF Core DbUpdateConcurrencyException, och ingenting sparas. Det felet är EF Cores eget och får inte
    // läcka in i Application, som inte känner till EF Core. Därför görs det här om till ConflictException,
    // som Application äger och API:t svarar 409 på (US-1.6, fjärde kriteriet).
    public async Task SaveChangesAsync()
    {
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException(IssueService.IssueHasChanged);
        }
    }
}
