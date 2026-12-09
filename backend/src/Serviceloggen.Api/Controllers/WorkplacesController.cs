using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Api.Auth;
using Serviceloggen.Application.Issues;

namespace Serviceloggen.Api.Controllers;

// Tar emot anrop som gäller en arbetsplats (fartyg eller terminal).
// Controllern är tunn med flit: den tar reda på vem som anropar, lämnar över till IssueService
// i Application och skickar tillbaka svaret. Behörighetsregeln finns inte här utan i IssueService.
// Klassen har inget [AllowAnonymous], så alla anrop kräver en giltig token (FallbackPolicy i Program.cs).
[ApiController]
[Route("api/workplaces")]
public class WorkplacesController : ControllerBase
{
    private readonly IssueService _issueService;

    public WorkplacesController(IssueService issueService)
    {
        _issueService = issueService;
    }

    // GET /api/workplaces/{id}/issues
    // Svarar 200 med de öppna problemen på arbetsplatsen, återkommande först (US-1.4).
    // Svarar 403 om arbetsplatsen inte är användarens egen (US-5.2, MB-3) och 401 utan giltig token.
    // "{id:int}" betyder att id måste vara ett heltal. Annars matchar adressen inte, och svaret blir 404.
    [HttpGet("{id:int}/issues")]
    public async Task<IActionResult> GetOpenIssues(int id)
    {
        // Vem som anropar kommer från token, aldrig från något som användaren själv kan skriva i anropet.
        // Det enda användaren väljer är id i adressen, och det kontrolleras mot token i IssueService.
        var user = User.ToCurrentUser();

        // Får användaren inte se arbetsplatsen kastas ForbiddenException här.
        // ApiExceptionHandler fångar den och svarar 403, så metoden behöver ingen egen felhantering.
        var issues = await _issueService.GetOpenIssuesAsync(user, id);

        // 200 med listan som JSON. En arbetsplats utan öppna problem ger en tom lista, inte ett fel.
        return Ok(issues);
    }
}
