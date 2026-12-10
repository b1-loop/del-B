using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Api.Auth;
using Serviceloggen.Api.Contracts;
using Serviceloggen.Application.Patterns;

namespace Serviceloggen.Api.Controllers;

// Tar emot anrop som gäller en rutt. Än så länge finns bara mönstervyn (US-3.2).
// Controllern är tunn med flit: den tar reda på vem som anropar och lämnar över till PatternService i Application.
// Behörighetsregeln finns där, inte här.
// Klassen har inget [AllowAnonymous], så alla anrop kräver en giltig token (FallbackPolicy i Program.cs).
[ApiController]
[Route("api/routes")]
public class RoutesController : ControllerBase
{
    private readonly PatternService _patternService;

    public RoutesController(PatternService patternService)
    {
        _patternService = patternService;
    }

    // GET /api/routes/{id}/patterns?from=2026-11-10&workplaceId=2
    // Svarar 200 med antal problem per kategori och de mest återkommande platserna på rutten (US-3.2).
    // "from" är periodens början. Utan from finns ingen gräns bakåt.
    // "workplaceId" begränsar till en arbetsplats på rutten. Utan den gäller svaret hela rutten.
    // "int?" betyder att värdet får saknas. Då är det null.
    // En period utan problem ger 200 med tomma listor, inte ett fel.
    // Svarar 403 för alla som inte är ruttansvariga för just den här rutten, och samma 403 om rutten inte finns
    // eller om arbetsplatsen inte ligger på rutten (MB-3). Svarar 400 om from inte är ett datum, och 401 utan giltig token.
    [HttpGet("{id:int}/patterns")]
    public async Task<IActionResult> GetPatterns(int id, [FromQuery] int? workplaceId, [FromQuery] DateTime? from)
    {
        var patterns = await _patternService.GetRoutePatternsAsync(User.ToCurrentUser(), id, workplaceId, QueryDates.ToUtc(from));

        return Ok(patterns);
    }
}
