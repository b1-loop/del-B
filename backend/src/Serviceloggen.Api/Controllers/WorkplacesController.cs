using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Api.Auth;
using Serviceloggen.Api.Contracts;
using Serviceloggen.Application.Issues;
using Serviceloggen.Application.Workplaces;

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
    private readonly WorkplaceService _workplaceService;

    public WorkplacesController(IssueService issueService, WorkplaceService workplaceService)
    {
        _issueService = issueService;
        _workplaceService = workplaceService;
    }

    // GET /api/workplaces/{id}
    // Svarar 200 med arbetsplatsens namn, typ och rutt och, för ett fartyg, den pågående avgången.
    // Det är rubriken i vyn med öppna problem, för alla som får se arbetsplatsen:
    // personal och skiftledare sin egen, ruttansvarig alla på sina rutter (US-5.2).
    // Svarar 403 för alla andra arbetsplatser (MB-3) och 401 utan giltig token.
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetWorkplace(int id)
    {
        // Controllern läser klockan och skickar tiden vidare, så att WorkplaceService går att testa med en fast tid.
        var overview = await _workplaceService.GetWorkplaceAsync(User.ToCurrentUser(), id, DateTime.UtcNow);

        return Ok(overview);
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

    // POST /api/workplaces/{id}/issues
    // Loggar ett nytt problem på arbetsplatsen (US-1.1, US-1.7).
    // Svarar 201 med det nya problemets id, och med adressen till problemet i svarshuvudet Location.
    // Svarar 400 med felen per fält om kategori, plats eller beskrivning saknas, 403 om användaren inte får
    // logga på arbetsplatsen (MB-3, US-5.2) och 401 utan giltig token.
    // ASP.NET läser anropets JSON och fyller i "request". Fält i JSON som klassen inte har, t.ex. ett påhittat
    // "createdById", slängs bort: det finns ingenstans att lägga dem.
    [HttpPost("{id:int}/issues")]
    public async Task<IActionResult> LogIssue(int id, LogIssueRequest request)
    {
        // Controllern skickar med tre saker som anropet inte får bestämma själv:
        // vem som loggar (ur token), var (ur adressen, kontrolleras mot token i IssueService) och när (serverns klocka).
        var issueId = await _issueService.LogIssueAsync(User.ToCurrentUser(), id, request, DateTime.UtcNow);

        // CreatedAtAction svarar 201 och räknar ut adressen till GET /api/issues/{id} åt oss,
        // så att den inte står hårdkodad här och blir fel om den adressen ändras.
        return CreatedAtAction(
            actionName: nameof(IssuesController.GetIssue),
            controllerName: "Issues",
            routeValues: new { id = issueId },
            value: new IssueCreatedResponse(issueId));
    }
}
