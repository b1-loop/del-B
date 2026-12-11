using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Api.Auth;
using Serviceloggen.Application.Admin;

namespace Serviceloggen.Api.Controllers;

// Tar emot det som bara admin får göra (#49 och #85, behörighetsmatrisen i Del A):
// se fartyg, avgångar, arbetsplatser och användare, och lägga in nya avgångar och användare.
// Controllern är tunn, som de andra. Att anroparen är admin kontrolleras i tjänsterna, inte här,
// så att regeln ligger på samma ställe som de andra behörighetsreglerna och går att testa utan HTTP.
// Klassen har inget [AllowAnonymous], så alla anrop kräver en giltig token (FallbackPolicy i Program.cs).
[ApiController]
[Route("api/admin")]
public class AdminController : ControllerBase
{
    private readonly AdminDepartureService _departureService;
    private readonly AdminUserService _userService;

    public AdminController(AdminDepartureService departureService, AdminUserService userService)
    {
        _departureService = departureService;
        _userService = userService;
    }

    // GET /api/admin/ships
    // Fartygen som går att välja när en avgång läggs in. Svarar 403 för alla andra än admin.
    [HttpGet("ships")]
    public async Task<IActionResult> GetShips()
    {
        return Ok(await _departureService.GetShipsAsync(User.ToCurrentUser()));
    }

    // GET /api/admin/departures
    // Alla fartygs pågående och kommande avgångar, tidigast först. Svarar 403 för alla andra än admin.
    [HttpGet("departures")]
    public async Task<IActionResult> GetDepartures()
    {
        return Ok(await _departureService.GetCurrentAndUpcomingAsync(User.ToCurrentUser(), DateTime.UtcNow));
    }

    // POST /api/admin/departures
    // Lägger in en avgång för ett fartyg. Anropet har fartygets id och de två tiderna.
    // Svarar 201 med avgången när den är sparad.
    // Svarar 400 om något saknas eller inte går ihop, t.ex. om ankomsten ligger före avgången.
    // Svarar 409 om fartyget redan har en avgång under den tiden.
    // Svarar 403 för alla andra än admin, och 401 utan giltig token.
    [HttpPost("departures")]
    public async Task<IActionResult> CreateDeparture(CreateDepartureRequest request)
    {
        var created = await _departureService.CreateAsync(User.ToCurrentUser(), request, DateTime.UtcNow);

        return StatusCode(StatusCodes.Status201Created, created);
    }

    // GET /api/admin/workplaces
    // Arbetsplatserna som går att välja när en användare läggs in. Svarar 403 för alla andra än admin.
    [HttpGet("workplaces")]
    public async Task<IActionResult> GetWorkplaces()
    {
        return Ok(await _userService.GetWorkplacesAsync(User.ToCurrentUser()));
    }

    // GET /api/admin/users
    // Alla användare, utan lösenord. Svarar 403 för alla andra än admin.
    [HttpGet("users")]
    public async Task<IActionResult> GetUsers()
    {
        return Ok(await _userService.GetUsersAsync(User.ToCurrentUser()));
    }

    // POST /api/admin/users
    // Lägger in en användare. Anropet har anställningsnummer, namn, roll och arbetsplats, men inget lösenord.
    // Svarar 201 med användaren och ett slumpat lösenord. Det är enda gången lösenordet lämnas ut.
    // Svarar 400 om något saknas eller inte går ihop, t.ex. om rollen är admin.
    // Svarar 409 om anställningsnumret redan finns.
    // Svarar 403 för alla andra än admin, och 401 utan giltig token.
    [HttpPost("users")]
    public async Task<IActionResult> CreateUser(CreateUserRequest request)
    {
        var created = await _userService.CreateAsync(User.ToCurrentUser(), request);

        // Svaret har ett lösenord i klartext. "no-store" säger åt webbläsare och mellanled att inte spara det.
        Response.Headers.CacheControl = "no-store";

        return StatusCode(StatusCodes.Status201Created, created);
    }
}
