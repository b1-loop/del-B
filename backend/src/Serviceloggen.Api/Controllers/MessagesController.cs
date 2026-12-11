using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Api.Auth;
using Serviceloggen.Application.Messages;

namespace Serviceloggen.Api.Controllers;

// Tar emot anrop som gäller ett enskilt passagerarmeddelande.
// Controllern är tunn, som de andra: vem som får ta bort avgörs i PassengerMessageService, inte här.
// Klassen har inget [AllowAnonymous], så alla anrop kräver en giltig token (FallbackPolicy i Program.cs).
[ApiController]
[Route("api/messages")]
public class MessagesController : ControllerBase
{
    private readonly PassengerMessageService _messageService;

    public MessagesController(PassengerMessageService messageService)
    {
        _messageService = messageService;
    }

    // DELETE /api/messages/{id}
    // Tar bort ett meddelande från passagerarsidan (US-4.3, UC-6 flöde 4a).
    // Det här är API:ts enda DELETE. Den raderar ingenting: meddelandet märks som borttaget och raden finns kvar.
    // För problem finns ingen DELETE alls, eftersom deras historik aldrig får ändras.
    // Svarar 204 när meddelandet är borttaget, också om det redan var det.
    // Svarar 403 om användaren inte är skiftledare, eller om meddelandet hör till ett annat fartyg eller inte finns.
    // Svarar 401 utan giltig token.
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Remove(int id)
    {
        await _messageService.RemoveAsync(User.ToCurrentUser(), id);

        // 204 No Content: det gick bra, och det finns inget att skicka tillbaka.
        return NoContent();
    }
}
