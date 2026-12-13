using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Workplaces;

// Regeln för vem som får se en arbetsplats och dess problem, enligt behörighetsmatrisen i Del A.
// Den ligger i en egen klass för att alla användningsfall ska ställa frågan på samma sätt.
// Stod regeln på flera ställen skulle de förr eller senare börja skilja sig åt.
public class WorkplaceAccess
{
    // Samma text oavsett varför det blev nej, så att svaret inte avslöjar om arbetsplatsen finns.
    private const string NotAllowed = "Du har inte behörighet att se den här arbetsplatsen.";

    private readonly IWorkplaceRepository _workplaces;

    public WorkplaceAccess(IWorkplaceRepository workplaces)
    {
        _workplaces = workplaces;
    }

    // Kastar ForbiddenException om användaren inte får se arbetsplatsen (US-5.2, MB-3).
    // Användningsfallen anropar den här först av allt. Blir det nej hämtas ingenting ur databasen.
    public async Task EnsureCanViewAsync(CurrentUser user, int workplaceId)
    {
        if (!await CanViewAsync(user, workplaceId))
        {
            throw new ForbiddenException(NotAllowed);
        }
    }

    // Texten när någon försöker logga eller ändra något utan att få det.
    private const string NotAllowedToChange = "Du har inte behörighet att logga eller ändra problem på den här arbetsplatsen.";

    // Kastar ForbiddenException om användaren inte får logga eller ändra problem på arbetsplatsen (MB-3, US-5.2).
    // Regeln är snävare än den för att se: bara personal och skiftledare, och bara på sin egen arbetsplats.
    // Ruttansvarig får läsa på sina rutter och admin på alla arbetsplatser (#87), men ingen av dem får ändra något.
    // Metoden frågar aldrig databasen. Både rollen och arbetsplatsen står i token.
    public void EnsureCanChange(CurrentUser user, int workplaceId)
    {
        if (!CanChange(user, workplaceId))
        {
            throw new ForbiddenException(NotAllowedToChange);
        }
    }

    // Avgör om användaren får logga eller ändra problem på arbetsplatsen.
    // "is ... or ..." frågar om rollen är en av de uppräknade. Alla andra roller, även sådana som läggs till senare, nekas.
    // Saknar användaren arbetsplats är WorkplaceId null, och null är aldrig lika med ett tal.
    public bool CanChange(CurrentUser user, int workplaceId)
    {
        return (user.Role is UserRole.Staff or UserRole.ShiftLeader) && user.WorkplaceId == workplaceId;
    }

    // Avgör om användaren får stänga problem på arbetsplatsen (KF-1, MB-1).
    // Regeln är den snävaste av de tre: bara skiftledaren, och bara på sin egen arbetsplats.
    // Personalen får logga och kommentera men inte stänga.
    public bool CanClose(CurrentUser user, int workplaceId)
    {
        return user.Role == UserRole.ShiftLeader && user.WorkplaceId == workplaceId;
    }

    // Avgör om användaren får se arbetsplatsen.
    // "switch" väljer en rad efter rollen. Understrecket sist fångar allt som inte nämns ovanför,
    // så en roll som läggs till senare nekas tills någon uttryckligen har släppt in den.
    // Metoden är "async" eftersom grenarna för ruttansvarig och admin frågar databasen.
    public async Task<bool> CanViewAsync(CurrentUser user, int workplaceId)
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

            // Admin får läsa på alla arbetsplatser (#87, beslut 92). Det avviker från Del A:s behörighetsmatris.
            // Admin har ingen egen arbetsplats och ingen rutt, så det enda som kontrolleras är att arbetsplatsen finns.
            // En arbetsplats som inte finns ger samma nej som för alla andra.
            // Raden gäller bara läsning. CanChange och CanClose ovanför räknar upp sina roller, och admin står inte där.
            UserRole.Admin => await _workplaces.ExistsAsync(workplaceId),

            // En roll som inte nämns ovanför nekas.
            _ => false
        };
    }
}
