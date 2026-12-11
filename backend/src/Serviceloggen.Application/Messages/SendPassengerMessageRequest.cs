namespace Serviceloggen.Application.Messages;

// Det som skickas in när skiftledaren skickar ett meddelande till passagerarna (US-4.1).
// Här finns bara texten och hur länge den ska visas. Vem som skickar kommer från token,
// vilken avgång från adressen och tiden från servern. Inget av det går att påverka genom anropet.
public record SendPassengerMessageRequest(string? Text, MessageDuration? VisibleFor);

// De färdiga valen för hur länge ett meddelande visas (UC-6 steg 3, beslut 69).
// En enum är en lista med namngivna värden. Appen skickar namnet som text, t.ex. "OneHour".
public enum MessageDuration
{
    ThirtyMinutes,
    OneHour,
    TwoHours,
    // Tills fartyget kommer fram.
    UntilArrival
}

// Svaret när ett meddelande har sparats.
public record SentPassengerMessage(
    // Meddelandets id.
    int Id,
    // Hur länge meddelandet visas, i UTC. Appen visar tiden som kvitto.
    DateTime VisibleUntil,
    // Avgångens publika kod, så att appen kan länka till sidan där passagerarna ser meddelandet
    // ("Se som passagerare" i wireframe V7).
    string PublicCode);
