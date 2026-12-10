using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Api.Auth;
using Serviceloggen.Application.Issues;

namespace Serviceloggen.Api.Controllers;

// Tar emot anrop som gäller ett enskilt problem.
// Controllern är tunn, som de andra: den tar reda på vem som anropar, lämnar över till IssueService
// och skickar tillbaka svaret. Vem som får läsa, kommentera och stänga avgörs i IssueService, inte här.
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
        var issue = await _issueService.GetIssueAsync(User.ToCurrentUser(), id);

        // Hit kommer vi bara om kontrollen gick igenom. Vid nej har IssueService kastat ForbiddenException,
        // som ApiExceptionHandler gör om till 403.
        return Ok(issue);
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
