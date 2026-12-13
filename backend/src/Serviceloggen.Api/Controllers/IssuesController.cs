using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Api.Auth;
using Serviceloggen.Api.Contracts;
using Serviceloggen.Application.Issues;

namespace Serviceloggen.Api.Controllers;

// Tar emot anrop som gäller ett enskilt problem.
// Controllern är tunn, som de andra: den tar reda på vem som anropar, lämnar över till IssueService
// och skickar tillbaka svaret. Vem som får läsa, kommentera, rätta och stänga avgörs i IssueService, inte här.
// Klassen har inget [AllowAnonymous], så alla anrop kräver en giltig token (FallbackPolicy i Program.cs).
// Det finns ingen metod för DELETE, och det ska det inte göra: inget problem raderas (KF-4).
[ApiController]
[Route("api/issues")]
public class IssuesController : ControllerBase
{
    private readonly IssueService _issueService;

    public IssuesController(IssueService issueService)
    {
        _issueService = issueService;
    }

    // GET /api/issues/{id}
    // Svarar 200 med problemet och dess historik, äldsta händelsen först (wireframe V4).
    // Svarar 403 om problemet hör till en arbetsplats som användaren inte får se, och samma 403
    // om det inte finns något problem med det id:t (MB-3). Svarar 401 utan giltig token.
    // "{id:int}" betyder att id måste vara ett heltal. Annars matchar adressen inte, och svaret blir 404.
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetIssue(int id)
    {
        // Vem som anropar kommer från token. Det enda användaren väljer själv är id i adressen.
        var issue = await _issueService.GetIssueAsync(User.ToCurrentUser(), id, DateTime.UtcNow);

        // Hit kommer vi bara om kontrollen gick igenom. Vid nej har IssueService kastat ForbiddenException,
        // som ApiExceptionHandler gör om till 403.
        return Ok(issue);
    }

    // GET /api/issues/search?workplaceId=2&q=hytt 7312&from=2025-12-10
    // Söker bland de stängda problemen på en arbetsplats, senast stängda först (US-3.3, KF-4).
    // "q" är söktexten. Varje ord ska finnas i platsen eller i kategorins namn. Utan q visas allt i perioden.
    // "from" är periodens början. Utan from finns ingen gräns bakåt.
    // Svarar 200 med högst 50 träffar. En sökning utan träffar ger en tom lista, inte ett fel.
    // Svarar 403 om användaren inte får se arbetsplatsen, och samma 403 om den inte finns eller inte angavs (MB-3).
    // Svarar 400 om söktexten är för lång eller from inte är ett datum. Svarar 401 utan giltig token.
    // [FromQuery] talar om att värdena hämtas ur adressens frågedel, alltså det som står efter frågetecknet.
    // Metoden heter "search" i adressen, och kan inte förväxlas med "{id:int}" ovan, som kräver ett heltal.
    [HttpGet("search")]
    public async Task<IActionResult> Search([FromQuery] int workplaceId, [FromQuery] string? q, [FromQuery] DateTime? from)
    {
        var hits = await _issueService.SearchClosedIssuesAsync(User.ToCurrentUser(), workplaceId, q, QueryDates.ToUtc(from));

        return Ok(hits);
    }

    // POST /api/issues/{id}/comments
    // Lägger till en kommentar i problemets historik (US-1.5).
    // Svarar 204 när kommentaren är sparad. 204 betyder "det gick bra, och det finns inget att skicka tillbaka":
    // den som vill se den nya historiken hämtar problemet igen med GET /api/issues/{id}.
    // Svarar 403 om användaren inte är personal eller skiftledare på problemets arbetsplats, eller om problemet
    // inte finns (MB-3). Svarar 400 om kommentaren är tom eller problemet är stängt. Svarar 401 utan giltig token.
    [HttpPost("{id:int}/comments")]
    public async Task<IActionResult> AddComment(int id, AddCommentRequest request)
    {
        // Vem som kommenterar kommer från token och tiden från serverns klocka, aldrig från anropet.
        await _issueService.AddCommentAsync(User.ToCurrentUser(), id, request, DateTime.UtcNow);

        return NoContent();
    }

    // PUT /api/issues/{id}
    // Rättar kategori, plats, svårighetsgrad och beskrivning på ett öppet problem (US-1.8).
    // PUT betyder "ersätt det som står med det här": anropet har alltid alla fyra fälten.
    // Svarar 204 när rättningen är sparad, och också när inget behövde ändras.
    // Svarar 403 om användaren inte får rätta problemet: det loggades av någon annan eller under ett tidigare skift,
    // det hör till en annan arbetsplats, rollen är fel eller problemet finns inte (MB-7, MB-3).
    // Svarar 400 om ett fält saknas eller problemet är stängt.
    // Svarar 409 om problemet har ändrats sedan användaren hämtade det. Svarar 401 utan giltig token.
    // Det som stod förut sparas i historiken. Det går inte att rätta utan spår.
    [HttpPut("{id:int}")]
    public async Task<IActionResult> CorrectIssue(int id, CorrectIssueRequest request)
    {
        // Vem som rättar kommer från token och tiden från serverns klocka, aldrig från anropet.
        await _issueService.CorrectIssueAsync(User.ToCurrentUser(), id, request, DateTime.UtcNow);

        return NoContent();
    }

    // POST /api/issues/{id}/close
    // Stänger problemet som Åtgärdad eller Kan inte åtgärdas ombord, med en kommentar om vad som gjordes (US-1.6).
    // Svarar 204 när problemet är stängt.
    // Svarar 403 om användaren inte är skiftledare på problemets arbetsplats, eller om problemet inte finns (MB-1, MB-3).
    // Svarar 400 om kommentaren saknas eller statusen inte är en av de två som stänger.
    // Svarar 409 om problemet har ändrats sedan användaren hämtade det. Svarar 401 utan giltig token.
    // Det är POST och inte DELETE: problemet tas inte bort, det får en ny status och finns kvar (KF-4).
    [HttpPost("{id:int}/close")]
    public async Task<IActionResult> CloseIssue(int id, CloseIssueRequest request)
    {
        // Vem som stänger kommer från token och tiden från serverns klocka, aldrig från anropet.
        await _issueService.CloseIssueAsync(User.ToCurrentUser(), id, request, DateTime.UtcNow);

        return NoContent();
    }
}
