using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Serviceloggen.Api.Contracts;
using Serviceloggen.Api.Security;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;

namespace Serviceloggen.Api.Controllers;

// Tar emot anrop som gäller inloggning (US-5.1).
// Controllern är tunn med flit: den tar emot HTTP-anropet, lämnar över till LoginService i Application
// och översätter svaret till en statuskod. Reglerna för inloggningen finns inte här.
// [ApiController] slår bland annat på den automatiska valideringen av LoginRequest.
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly LoginService _loginService;

    public AuthController(LoginService loginService)
    {
        _loginService = loginService;
    }

    // POST /api/auth/login
    // Svarar 200 med token, roll och arbetsplats om uppgifterna stämmer, annars 401.
    // ASP.NET läser JSON-innehållet i anropet och fyller LoginRequest innan metoden körs.
    // [AllowAnonymous]: inloggningen är den enda endpoint som måste gå att nå utan token.
    [AllowAnonymous]
    // Högst ett visst antal försök per minut och avsändare, annars 429. Se LoginRateLimit.
    [EnableRateLimiting(LoginRateLimit.PolicyName)]
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        // Controllern läser klockan och skickar tiden vidare, så att LoginService går att testa med en fast tid.
        var result = await _loginService.LoginAsync(request.EmployeeNumber, request.Password, DateTime.UtcNow);

        if (result is null)
        {
            // 401 betyder "du är inte inloggad". Texten är densamma oavsett vad som var fel,
            // så att svaret inte avslöjar om anställningsnumret finns (US-5.1, MB-6).
            // Problem(...) bygger ett felsvar i standardformatet ProblemDetails.
            return Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Fel anställningsnummer eller lösenord");
        }

        // 200 med LoginResult som JSON. Det är en DTO, så lösenordets hash kan inte följa med.
        return Ok(result);
    }

    // GET /api/auth/me
    // Svarar med vem som är inloggad, utifrån token i anropet. Appen använder den för att
    // ta reda på roll och arbetsplats när sidan laddas om (US-5.1).
    // Metoden har inget [AllowAnonymous], så den kräver en giltig token. Utan en svarar kedjan 401
    // innan metoden körs.
    [HttpGet("me")]
    public IActionResult Me()
    {
        // "User" är den inloggade användaren, som middleware har byggt upp från uppgifterna i token.
        // Här finns inget anrop till databasen: allt som behövs står i token, och signaturen
        // garanterar att det är API:t självt som har skrivit det.
        var workplaceId = User.FindFirstValue(TokenClaims.WorkplaceId);

        return Ok(new CurrentUserResponse(
            int.Parse(User.FindFirstValue(TokenClaims.UserId)!),
            User.FindFirstValue(TokenClaims.Name)!,
            User.FindFirstValue(TokenClaims.Role)!,
            workplaceId is null ? null : int.Parse(workplaceId)));
    }
}
