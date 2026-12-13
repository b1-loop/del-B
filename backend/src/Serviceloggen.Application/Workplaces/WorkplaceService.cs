using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Workplaces;

// Användningsfallen som rör arbetsplatser.
public class WorkplaceService
{
    private readonly IWorkplaceRepository _workplaces;
    private readonly WorkplaceAccess _access;

    public WorkplaceService(IWorkplaceRepository workplaces, WorkplaceAccess access)
    {
        _workplaces = workplaces;
        _access = access;
    }

    // Hämtar översikten för en arbetsplats som användaren får se: namn, typ, rutt och pågående avgång.
    // Personal och skiftledare får sin egen, ruttansvarig alla på sina rutter (US-5.2).
    // Kastar ForbiddenException för alla andra arbetsplatser, även sådana som inte finns (MB-3).
    public async Task<WorkplaceOverview> GetWorkplaceAsync(CurrentUser user, int workplaceId, DateTime utcNow)
    {
        // Samma kontroll som för arbetsplatsens problem, och den kommer först.
        await _access.EnsureCanViewAsync(user, workplaceId);

        var overview = await _workplaces.GetOverviewAsync(workplaceId, utcNow);

        // Kontrollen ovanför gick igenom, så arbetsplatsen ska finnas. Gör den inte det är det ett fel i datan,
        // t.ex. en token som pekar på en arbetsplats som har försvunnit. Det blir 500 och en rad i loggen.
        return overview
            ?? throw new InvalidOperationException($"Arbetsplatsen {workplaceId} gick inte att läsa för användaren {user.Id}.");
    }

    // Hämtar den inloggade användarens egen arbetsplats och dess pågående avgång (US-5.1, US-1.4).
    // Det finns ingen parameter för vilken arbetsplats det gäller. Den tas från användaren,
    // så det går inte att fråga efter någon annans (US-5.2).
    // Tiden skickas in i stället för att läsas från klockan, så att metoden går att testa med en fast tid.
    public async Task<WorkplaceOverview> GetMyWorkplaceAsync(CurrentUser user, DateTime utcNow)
    {
        // Bara personal och skiftledare har en arbetsplats (behörighetsmatrisen).
        // Ruttansvarig och admin har ingen, och nekas därför här.
        var hasWorkplaceRole = user.Role is UserRole.Staff or UserRole.ShiftLeader;

        if (!hasWorkplaceRole || user.WorkplaceId is null)
        {
            throw new ForbiddenException("Ditt konto är inte kopplat till någon arbetsplats.");
        }

        // ".Value" hämtar talet ur "int?". Det är säkert här, eftersom null kontrollerades ovanför.
        var overview = await _workplaces.GetOverviewAsync(user.WorkplaceId.Value, utcNow);

        // Det här ska inte kunna hända: databasen tillåter inte att en arbetsplats med användare tas bort.
        // Händer det ändå är det ett fel i datan och inte något användaren har gjort. Då kastas ett vanligt fel,
        // som felhanteringen gör om till 500 och skriver i loggen.
        return overview
            ?? throw new InvalidOperationException($"Arbetsplatsen {user.WorkplaceId} som användaren {user.Id} hör till finns inte.");
    }

    // Hämtar arbetsplatserna som den inloggade får välja bland: för ruttansvarig de på hens rutter
    // (US-5.2, andra kriteriet), för admin alla som finns (#87, beslut 92).
    // Även här finns ingen parameter för vems rutter det gäller. De slås upp på användarens eget id,
    // så det går inte att fråga efter någon annans.
    public async Task<IReadOnlyList<WorkplaceSummary>> GetManagedWorkplacesAsync(CurrentUser user)
    {
        // "switch" väljer en rad efter rollen, som i WorkplaceAccess. Personal och skiftledare har en arbetsplats
        // och använder GetMyWorkplaceAsync i stället. De hamnar på sista raden och nekas,
        // och det gör också en roll som läggs till senare.
        return user.Role switch
        {
            UserRole.RouteManager => await _workplaces.GetManagedByAsync(user.Id),
            UserRole.Admin => await _workplaces.GetAllAsync(),
            _ => throw new ForbiddenException("Du har inga arbetsplatser att välja bland.")
        };
    }
}
