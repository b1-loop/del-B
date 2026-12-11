using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Api.Auth;
using Serviceloggen.Application.Handovers;

namespace Serviceloggen.Api.Controllers;

// Tar emot anrop som gäller överlämningar som redan är gjorda: läsa dem och kvittera dem (US-2.2).
// Själva överlämnandet ligger i ShiftsController, eftersom det utgår från ett skift.
// Controllern är tunn, som de andra: vem som får se och göra vad avgörs i HandoverService.
// Klassen har inget [AllowAnonymous], så alla anrop kräver en giltig token (FallbackPolicy i Program.cs).
[ApiController]
[Route("api/handovers")]
public class HandoversController : ControllerBase
{
    private readonly HandoverService _handoverService;

    public HandoversController(HandoverService handoverService)
    {
        _handoverService = handoverService;
    }

    // GET /api/handovers/pending
    // Svarar 200 med överlämningarna som väntar på att jag ska kvittera dem, äldst först (UC-4 steg 1 och 2).
    // Varje överlämning har kommentaren, vem som lämnade över och när, och problemen som följde med.
    // Listan är tom om inget väntar. Adressen har inget id: API:t utgår från vem som är inloggad.
    // Svarar 403 för alla andra roller än skiftledare och 401 utan giltig token.
    [HttpGet("pending")]
    public async Task<IActionResult> GetPending()
    {
        var pending = await _handoverService.GetPendingAsync(User.ToCurrentUser(), DateTime.UtcNow);

        return Ok(pending);
    }

    // GET /api/handovers/sent
    // Svarar 200 med mina egna senaste överlämningar, nyast först och högst fem (US-2.2, andra kriteriet).
    // Varje överlämning har namnet på den som kvitterade och tiden, eller null för båda om ingen har kvitterat.
    // Listan är tom om jag inte har lämnat över något. Adressen har inget id: API:t utgår från vem som är inloggad.
    // Svarar 403 för alla andra roller än skiftledare och 401 utan giltig token.
    [HttpGet("sent")]
    public async Task<IActionResult> GetSent()
    {
        var sent = await _handoverService.GetSentAsync(User.ToCurrentUser(), DateTime.UtcNow);

        return Ok(sent);
    }

    // POST /api/handovers/{id}/acknowledge
    // Kvitterar en överlämning: sparar att jag har läst den, och när (US-2.2).
    // Anropet har inget innehåll. Vem som kvitterar kommer från token och tiden från serverns klocka.
    // Svarar 204 när kvitteringen är sparad.
    // Svarar 403 om överlämningen inte är riktad till mig, eller inte finns.
    // Svarar 400 om den redan är kvitterad. Svarar 401 utan giltig token.
    [HttpPost("{id:int}/acknowledge")]
    public async Task<IActionResult> Acknowledge(int id)
    {
        await _handoverService.AcknowledgeAsync(User.ToCurrentUser(), id, DateTime.UtcNow);

        return NoContent();
    }
}
