using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Api.Auth;
using Serviceloggen.Application.Handovers;
using Serviceloggen.Application.Workplaces;

namespace Serviceloggen.Api.Controllers;

// Tar emot anrop som gäller "mig", den inloggade användaren.
// Adresserna under /api/me har inget id. Vem det gäller står i token, så det finns inget id att byta ut (US-5.2).
// Klassen har inget [AllowAnonymous], så alla anrop kräver en giltig token.
[ApiController]
[Route("api/me")]
public class MeController : ControllerBase
{
    private readonly WorkplaceService _workplaceService;
    private readonly HandoverService _handoverService;

    public MeController(WorkplaceService workplaceService, HandoverService handoverService)
    {
        _workplaceService = workplaceService;
        _handoverService = handoverService;
    }

    // GET /api/me/shift
    // Svarar 200 med mitt pågående skift och om det redan är överlämnat (UC-3, förvillkoret för US-2.1).
    // Svarar 204 om jag är skiftledare men inte har något skift just nu. 204 betyder "frågan gick bra,
    // och det finns inget att visa". Det är inget fel att vara ledig.
    // Svarar 403 för alla andra roller än skiftledare och 401 utan giltig token.
    [HttpGet("shift")]
    public async Task<IActionResult> GetMyShift()
    {
        var shift = await _handoverService.GetMyShiftAsync(User.ToCurrentUser(), DateTime.UtcNow);

        // "is null" skiljer de två lyckade svaren åt: inget skift ger 204, annars 200 med skiftet.
        return shift is null ? NoContent() : Ok(shift);
    }

    // GET /api/me/workplace
    // Svarar 200 med min arbetsplats och, för ett fartyg, den pågående avgången (US-5.1, US-1.4).
    // Svarar 403 för roller utan arbetsplats (ruttansvarig och admin) och 401 utan giltig token.
    [HttpGet("workplace")]
    public async Task<IActionResult> GetMyWorkplace()
    {
        // Controllern läser klockan och skickar tiden vidare, så att WorkplaceService går att testa med en fast tid.
        var overview = await _workplaceService.GetMyWorkplaceAsync(User.ToCurrentUser(), DateTime.UtcNow);

        return Ok(overview);
    }

    // GET /api/me/workplaces
    // Svarar 200 med arbetsplatserna på de rutter jag ansvarar för, med antalet öppna problem på var och en (US-5.2).
    // Det är ruttansvarigs motsvarighet till endpointen ovanför: hon har ingen egen arbetsplats utan flera att välja bland.
    // Svarar 403 för alla andra roller och 401 utan giltig token.
    [HttpGet("workplaces")]
    public async Task<IActionResult> GetManagedWorkplaces()
    {
        var workplaces = await _workplaceService.GetManagedWorkplacesAsync(User.ToCurrentUser());

        // En ruttansvarig utan rutter får en tom lista, inte ett fel.
        return Ok(workplaces);
    }
}
