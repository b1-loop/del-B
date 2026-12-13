using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Patterns;

// Regeln för vem som får läsa en rutts mönster och mätvärden.
// PatternService och MetricsService ställer frågan här, på ett ställe, så att de aldrig kan ge olika svar.
// Klassen är "static": den har inget eget tillstånd, bara en metod som räknar på det den får in.
// Därför behöver den inte skapas eller registreras någonstans.
public static class RouteAccess
{
    // Hämtar rutten om användaren får läsa den, annars null.
    // Null betyder "får inte" eller "finns inte". De två ger samma svar, så att ingen kan ta reda på vilka rutter som finns (MB-3).
    public static async Task<ManagedRoute?> GetReadableRouteAsync(IPatternRepository routes, CurrentUser user, int routeId)
    {
        return user.Role switch
        {
            // Ruttansvarig: rollen räcker inte. Användaren måste också stå som ansvarig för just den här rutten.
            UserRole.RouteManager => await routes.GetRouteManagedByAsync(routeId, user.Id),

            // Admin får läsa alla rutter som finns (#87, beslut 92). Det avviker från Del A:s behörighetsmatris.
            UserRole.Admin => await routes.GetRouteAsync(routeId),

            // Personal och skiftledare nekas, och databasen tillfrågas aldrig. Det gör också en roll som läggs till senare.
            _ => null
        };
    }
}