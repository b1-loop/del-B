namespace Serviceloggen.Application.Exceptions;

// Felet som kastas när en inloggad användare försöker göra något som rollen eller arbetsplatsen inte tillåter,
// t.ex. läsa problem på en annan arbetsplats än sin egen (US-5.2, MB-3).
// Det finns som en egen klass för att API:t ska kunna känna igen det och svara med 403.
// Jämför med DomainException i Domain: den gäller regler för själva sakerna (400),
// medan det här felet gäller vem som får göra vad.
public class ForbiddenException : Exception
{
    // Texten visas för användaren. Den ska inte avslöja något om det som nekades,
    // t.ex. om arbetsplatsen eller problemet finns.
    public ForbiddenException(string message) : base(message)
    {
    }
}
