using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Api.Auth;
using Serviceloggen.Api.Contracts;
using Serviceloggen.Application.Handovers;

namespace Serviceloggen.Api.Controllers;

// Tar emot anrop som gäller ett enskilt skift.
// Controllern är tunn, som de andra: den tar reda på vem som anropar, lämnar över till HandoverService
// och skickar tillbaka svaret. Vem som får lämna över, och när, avgörs i HandoverService, inte här.
// Klassen har inget [AllowAnonymous], så alla anrop kräver en giltig token (FallbackPolicy i Program.cs).
[ApiController]
[Route("api/shifts")]
public class ShiftsController : ControllerBase
{
    private readonly HandoverService _handoverService;

    public ShiftsController(HandoverService handoverService)
    {
        _handoverService = handoverService;
    }

    // POST /api/shifts/{id}/handover
    // Lämnar över skiftet till nästa skift, med en kommentar (US-2.1). Alla öppna problem på arbetsplatsen
    // följer med. Anropet innehåller bara kommentaren: det finns inget fält för att välja problem (KF-7).
    // Svarar 201 med överlämningens id när den är sparad.
    // Svarar 403 om användaren inte är skiftledare på just det här skiftet, eller om skiftet inte finns.
    // Svarar 400 om kommentaren saknas, om skiftet inte pågår eller om det redan är överlämnat.
    // Svarar 401 utan giltig token.
    [HttpPost("{id:int}/handover")]
    public async Task<IActionResult> HandOver(int id, HandOverRequest request)
    {
        // Vem som lämnar över kommer från token och tiden från serverns klocka, aldrig från anropet.
        var handoverId = await _handoverService.HandOverAsync(User.ToCurrentUser(), id, request, DateTime.UtcNow);

        // 201 Created: något nytt har skapats. Svaret har ingen adress till överlämningen (rubriken Location),
        // eftersom det inte finns någon endpoint som hämtar en enskild överlämning.
        return StatusCode(StatusCodes.Status201Created, new HandoverCreatedResponse(handoverId));
    }
}
