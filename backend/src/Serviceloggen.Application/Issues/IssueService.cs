using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Issues;

// Användningsfallen som rör problem. Varje metod börjar med att kontrollera att användaren
// får göra det hen ber om, och går först därefter till databasen genom ett kontrakt.
// Det är här behörighetsmatrisen från Del A blir kod: kontrollen görs i API:t, aldrig bara i appen.
public class IssueService
{
    // Samma text oavsett varför det blev nej, så att svaret inte avslöjar om arbetsplatsen finns.
    private const string NotYourWorkplace = "Du har inte behörighet att se problem på den här arbetsplatsen.";

    private readonly IIssueRepository _issues;
    private readonly IWorkplaceRepository _workplaces;

    // Kontrakten kommer in genom konstruktorn (dependency injection).
    // Klassen vet inte att det är EF Core och PostgreSQL bakom.
    public IssueService(IIssueRepository issues, IWorkplaceRepository workplaces)
    {
        _issues = issues;
        _workplaces = workplaces;
    }

    // Hämtar de öppna problemen på en arbetsplats (US-1.4).
    // Kastar ForbiddenException om användaren inte får se arbetsplatsen (US-5.2, MB-3).
    public async Task<IReadOnlyList<OpenIssueItem>> GetOpenIssuesAsync(CurrentUser user, int workplaceId)
    {
        // Kontrollen kommer först. Blir det nej ställs aldrig någon fråga till databasen.
        if (!await CanViewWorkplaceAsync(user, workplaceId))
        {
            throw new ForbiddenException(NotYourWorkplace);
        }

        return await _issues.GetOpenByWorkplaceAsync(workplaceId);
    }

    // Avgör om användaren får se problemen på en arbetsplats, enligt behörighetsmatrisen.
    // "switch" väljer en rad efter rollen. Understrecket sist fångar allt som inte nämns ovanför,
    // så en roll som läggs till senare nekas tills någon uttryckligen har släppt in den.
    // Metoden är "async" eftersom ruttansvarigs gren frågar databasen.
    private async Task<bool> CanViewWorkplaceAsync(CurrentUser user, int workplaceId)
    {
        return user.Role switch
        {
            // Personal och skiftledare ser bara sin egen arbetsplats (KF-3).
            // Saknar användaren arbetsplats är WorkplaceId null, och null är aldrig lika med ett tal.
            // Arbetsplatsen står i token, så här behövs ingen fråga till databasen.
            UserRole.Staff or UserRole.ShiftLeader => user.WorkplaceId == workplaceId,

            // Ruttansvarig ser arbetsplatserna på de rutter hen ansvarar för (US-5.2).
            // Rutterna står inte i token utan slås upp vid varje anrop, så att en ändring gäller direkt.
            // Det krävs alltså både rollen och en koppling i databasen.
            UserRole.RouteManager => await _workplaces.IsOnRouteManagedByAsync(workplaceId, user.Id),

            // Admin lägger in användare och avgångar men ser inga problem.
            _ => false
        };
    }
}
