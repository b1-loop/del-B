using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Workplaces;

namespace Serviceloggen.Application.Issues;

// Användningsfallen som rör problem. Varje metod börjar med att kontrollera att användaren
// får göra det hen ber om, och går först därefter till databasen genom ett kontrakt.
// Det är här behörighetsmatrisen från Del A blir kod: kontrollen görs i API:t, aldrig bara i appen.
public class IssueService
{
    private readonly IIssueRepository _issues;
    private readonly WorkplaceAccess _access;

    // Det klassen behöver kommer in genom konstruktorn (dependency injection):
    // kontraktet för att hämta problem, och regeln för vem som får se en arbetsplats.
    public IssueService(IIssueRepository issues, WorkplaceAccess access)
    {
        _issues = issues;
        _access = access;
    }

    // Hämtar de öppna problemen på en arbetsplats (US-1.4).
    // Kastar ForbiddenException om användaren inte får se arbetsplatsen (US-5.2, MB-3).
    public async Task<IReadOnlyList<OpenIssueItem>> GetOpenIssuesAsync(CurrentUser user, int workplaceId)
    {
        // Kontrollen kommer först. Blir det nej ställs aldrig någon fråga efter problemen.
        await _access.EnsureCanViewAsync(user, workplaceId);

        return await _issues.GetOpenByWorkplaceAsync(workplaceId);
    }

    // Samma text oavsett om problemet saknas eller hör till en annan arbetsplats,
    // så att svaret inte avslöjar vilka problem som finns (MB-3, beslut 35).
    private const string IssueNotAllowed = "Du har inte behörighet att se det här problemet.";

    // Hämtar ett problem med sin historik (wireframe V4).
    // Kastar ForbiddenException om problemet hör till en arbetsplats som användaren inte får se,
    // eller om det inte finns alls (MB-3).
    public async Task<IssueDetails> GetIssueAsync(CurrentUser user, int issueId)
    {
        // Här måste problemet hämtas först: det är problemet som säger vilken arbetsplats det hör till.
        // Det hämtade lämnas inte ut förrän kontrollen nedanför har gått igenom.
        var issue = await _issues.GetDetailsAsync(issueId);

        // Ett problem som inte finns ger samma nej som ett problem på någon annans arbetsplats.
        if (issue is null)
        {
            throw new ForbiddenException(IssueNotAllowed);
        }

        // Samma regel som för listan över öppna problem: får användaren se arbetsplatsen
        // får hen se problemen på den, annars inte.
        if (!await _access.CanViewAsync(user, issue.WorkplaceId))
        {
            throw new ForbiddenException(IssueNotAllowed);
        }

        return issue;
    }
}
