using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Serviceloggen.Api.Controllers;

// HealthController svarar på frågan "lever API:t?".
// Den finns för att vi, CI och driftmiljön ska kunna kontrollera att appen har startat,
// utan att behöva logga in eller röra databasen.

// [ApiController] slår på hjälp som passar ett API, t.ex. automatiska 400-svar vid ogiltig indata.
[ApiController]
// [Route] bestämmer adressen. Alla metoder i klassen nås under /api/health.
[Route("api/health")]
// [AllowAnonymous] undantar klassen från regeln att alla endpoints kräver inloggning.
// Hälsokontrollen måste gå att nå utan token, eftersom driftmiljön använder den.
[AllowAnonymous]
// ControllerBase är basklassen för controllers som svarar med data (JSON) och inte med HTML-sidor.
public class HealthController : ControllerBase
{
    // Svarar på GET /api/health med 200 OK och en liten JSON-text.
    // IActionResult betyder "ett HTTP-svar", alltså både statuskod och innehåll.
    [HttpGet]
    public IActionResult Get()
    {
        // Ok(...) ger statuskoden 200. Objektet görs automatiskt om till JSON: {"status":"ok"}.
        return Ok(new { status = "ok" });
    }
}
