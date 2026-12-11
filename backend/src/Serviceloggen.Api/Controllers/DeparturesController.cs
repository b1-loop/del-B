using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Api.Auth;
using Serviceloggen.Application.Messages;

namespace Serviceloggen.Api.Controllers;

// Tar emot anrop som gäller en enskild avgång.
// Controllern är tunn, som de andra: den tar reda på vem som anropar, lämnar över till PassengerMessageService
// och skickar tillbaka svaret. Vem som får skicka, och till vilken avgång, avgörs i tjänsten, inte här.
// Klassen har inget [AllowAnonymous], så alla anrop kräver en giltig token (FallbackPolicy i Program.cs).
[ApiController]
[Route("api/departures")]
public class DeparturesController : ControllerBase
{
    private readonly PassengerMessageService _messageService;

    public DeparturesController(PassengerMessageService messageService)
    {
        _messageService = messageService;
    }

    // POST /api/departures/{id}/messages
    // Skickar ett meddelande till passagerarna på avgången (US-4.1, UC-6).
    // Anropet innehåller bara texten och hur länge den ska visas.
    // Svarar 201 med meddelandets id, tiden det visas till och avgångens publika kod.
    // Svarar 403 om användaren inte är skiftledare (MB-5), eller om avgången inte hör till hens fartyg eller inte finns.
    // Svarar 400 om texten är tom eller längre än 200 tecken (MB-5), om inget tidsval är gjort eller om avgången inte pågår.
    // Svarar 401 utan giltig token.
    [HttpPost("{id:int}/messages")]
    public async Task<IActionResult> SendMessage(int id, SendPassengerMessageRequest request)
    {
        // Vem som skickar kommer från token och tiden från serverns klocka, aldrig från anropet.
        var sent = await _messageService.SendAsync(User.ToCurrentUser(), id, request, DateTime.UtcNow);

        // 201 Created: något nytt har skapats.
        return StatusCode(StatusCodes.Status201Created, sent);
    }
}
