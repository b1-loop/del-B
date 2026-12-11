using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Serviceloggen.Api.Security;
using Serviceloggen.Application.Messages;

namespace Serviceloggen.Api.Controllers;

// Tar emot anrop från passagerarsidan. Det här är den enda delen av API:t, utöver inloggningen,
// som går att anropa utan token (KF-8). [AllowAnonymous] är det som öppnar den: utan det attributet
// hade FallbackPolicy i Program.cs krävt inloggning, som för alla andra controllers.
// Allt under /api/public är alltså synligt för vem som helst. Lägg aldrig något internt här (MB-4).
// [EnableRateLimiting] sätter ett tak för antalet anrop per avsändare, se PublicPageRateLimit.
[ApiController]
[Route("api/public")]
[AllowAnonymous]
[EnableRateLimiting(PublicPageRateLimit.PolicyName)]
public class PublicController : ControllerBase
{
    private readonly PassengerMessageService _messageService;

    public PublicController(PassengerMessageService messageService)
    {
        _messageService = messageService;
    }

    // GET /api/public/departures/{publicCode}/messages
    // De aktiva meddelandena för avgången med den publika koden, nyast först (US-4.2, UC-7).
    // Svarar 200 med ruttens namn, avgångstiden och meddelandenas text och tid. Inget annat (MB-4).
    // Svarar 404 "Avgången hittades inte" om koden inte finns eller inte ser ut som en kod.
    // Svarar 429 om avsändaren har gjort för många anrop den senaste minuten.
    [HttpGet("departures/{publicCode}/messages")]
    public async Task<IActionResult> GetMessages(string publicCode)
    {
        var page = await _messageService.GetForPassengersAsync(publicCode, DateTime.UtcNow);

        if (page is null)
        {
            // Samma svar oavsett varför koden inte gav någon träff, så att svaret inte avslöjar något (UC-7, felflöde 1a).
            // Problem() bygger ett felsvar i samma format som resten av API:t (ProblemDetails).
            return Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Avgången hittades inte",
                detail: "Kontrollera att länken är rätt.");
        }

        return Ok(page);
    }
}
