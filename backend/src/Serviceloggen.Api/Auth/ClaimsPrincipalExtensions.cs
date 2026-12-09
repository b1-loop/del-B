using System.Security.Claims;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Api.Auth;

// Hjälpmetod som översätter den inloggade användaren från HTTP-världen till Application.
// ClaimsPrincipal är ASP.NET Cores typ för "den som anropar": en samling uppgifter (claims) ur token.
// CurrentUser är vår egen lilla typ som användningsfallen tar emot.
// Översättningen ligger på ett ställe, så att alla controllers gör den likadant.
public static class ClaimsPrincipalExtensions
{
    // En "extension method": ordet "this" gör att metoden kan anropas som User.ToCurrentUser() i en controller.
    // Den ska bara anropas i endpoints som kräver inloggning. Där finns uppgifterna alltid,
    // eftersom token är skapad av JwtTokenService och signaturen redan är kontrollerad.
    // Utropstecknen ("!") säger just det till kompilatorn: värdet finns.
    public static CurrentUser ToCurrentUser(this ClaimsPrincipal principal)
    {
        var id = int.Parse(principal.FindFirstValue(TokenClaims.UserId)!);

        // Rollen står som text i token, t.ex. "Staff". Enum.Parse gör om den till enumen UserRole.
        var role = Enum.Parse<UserRole>(principal.FindFirstValue(TokenClaims.Role)!);

        // Arbetsplatsen saknas i token för ruttansvarig och admin. Då blir värdet null.
        var workplaceClaim = principal.FindFirstValue(TokenClaims.WorkplaceId);
        int? workplaceId = workplaceClaim is null ? null : int.Parse(workplaceClaim);

        return new CurrentUser(id, role, workplaceId);
    }
}
