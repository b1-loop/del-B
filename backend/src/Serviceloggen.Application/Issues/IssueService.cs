using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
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
}
