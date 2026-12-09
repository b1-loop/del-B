using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Workplaces;

// Användningsfallen som rör arbetsplatser.
public class WorkplaceService
{
    private readonly IWorkplaceRepository _workplaces;

    public WorkplaceService(IWorkplaceRepository workplaces)
    {
        _workplaces = workplaces;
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
}
