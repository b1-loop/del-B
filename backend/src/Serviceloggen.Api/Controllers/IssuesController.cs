using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Api.Auth;
using Serviceloggen.Application.Issues;

namespace Serviceloggen.Api.Controllers;

// Tar emot anrop som gäller ett enskilt problem.
// Controllern är tunn, som de andra: den tar reda på vem som anropar, lämnar över till IssueService
// och skickar tillbaka svaret. Vem som får läsa problemet avgörs i IssueService, inte här.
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
}
