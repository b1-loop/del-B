namespace Serviceloggen.Application.Exceptions;

// Felet som kastas när en ändring bygger på en gammal bild av det som ska ändras,
// t.ex. när skiftledaren stänger ett problem som någon annan har kommenterat under tiden (US-1.6, fjärde kriteriet).
// Det finns som en egen klass för att API:t ska kunna känna igen det och svara med 409 Conflict.
// Skillnaden mot de andra felen: ForbiddenException (403) betyder att användaren inte får göra det,
// DomainException (400) att det inte går att göra så. Det här felet betyder att det går, men inte på den
// version användaren tittade på. Hen behöver se det senaste läget och försöka igen.
public class ConflictException : Exception
{
    public ConflictException(string message) : base(message)
    {
    }
}
