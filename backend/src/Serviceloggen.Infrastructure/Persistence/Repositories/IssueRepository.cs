using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Issues;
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
    // bara de sex värden som OpenIssueItem består av.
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
            // Återkommande först. "descending" behövs eftersom false sorteras före true.
            // Därefter äldst först, så att det som har väntat längst hamnar högst upp.
            orderby issue.IsRecurring descending, issue.CreatedAt
            // Projektionen: plocka ihop en rad till listan ur de tre tabellerna.
            select new OpenIssueItem(
                issue.Id,
                issue.Location,
                category.Name,
                createdBy.Name,
                issue.CreatedAt,
                issue.IsRecurring);

        // Först här skickas frågan till databasen. Raderna ovanför beskriver bara vad vi vill ha.
        return await query.ToListAsync();
    }
}
