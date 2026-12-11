using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.Application.Messages;

// Användningsfallet "skicka meddelande till passagerare" (UC-6, US-4.1).
// Tjänsten avgör vem som får skicka, till vilken avgång och hur länge meddelandet visas.
// Reglerna för själva texten (krävs, högst 200 tecken) äger entiteten PassengerMessage.
// Klassen ligger i Application, eftersom den beskriver vad appen gör, utan att känna till HTTP eller databasen.
public class PassengerMessageService
{
    // Texten när någon som inte är skiftledare försöker skicka (KF-1, MB-5).
    public const string OnlyShiftLeaders = "Bara skiftledare får skicka meddelanden till passagerarna.";

    // Samma text oavsett om avgången saknas eller hör till ett annat fartyg,
    // så att svaret inte avslöjar vilka avgångar som finns (samma tanke som MB-3).
    public const string NotYourDeparture = "Du har inte behörighet att skicka meddelanden för den här avgången.";

    public const string DepartureNotOngoing = "Avgången pågår inte just nu. Meddelanden kan bara skickas under en pågående avgång.";
    public const string DurationRequired = "Välj hur länge meddelandet ska visas.";

    private readonly IPassengerMessageRepository _messages;

    public PassengerMessageService(IPassengerMessageRepository messages)
    {
        _messages = messages;
    }

    // Skickar ett meddelande till passagerarna på en avgång och svarar med kvittot.
    // Ordningen är densamma som i de andra tjänsterna: först behörighet, sedan reglerna, sist sparas något.
    public async Task<SentPassengerMessage> SendAsync(
        CurrentUser user, int departureId, SendPassengerMessageRequest request, DateTime utcNow)
    {
        // 1. Bara skiftledare skickar meddelanden (behörighetsmatrisen, KF-1). Rollen står i token,
        //    så personal nekas innan något har hämtats ur databasen (MB-5).
        if (user.Role != UserRole.ShiftLeader)
        {
            throw new ForbiddenException(OnlyShiftLeaders);
        }

        // 2. Hör avgången till skiftledarens eget fartyg? En avgång som inte finns ger samma nej som någon annans.
        var departure = await _messages.GetDepartureAsync(departureId);
        if (departure is null || departure.ShipId != user.WorkplaceId)
        {
            throw new ForbiddenException(NotYourDeparture);
        }

        // 3. Pågår avgången? Frågan ställs till entiteten, som äger regeln (US-4.1, första kriteriet).
        //    Ett meddelande till en avgång som redan har kommit fram skulle inte nå någon.
        if (!departure.IsOngoingAt(utcNow))
        {
            throw new DomainException(DepartureNotOngoing);
        }

        // 4. Hur länge ska det visas? Valet måste finnas.
        if (request.VisibleFor is null)
        {
            throw new DomainException(DurationRequired);
        }

        var visibleUntil = VisibleUntil(request.VisibleFor.Value, utcNow, departure.ArrivesAt);

        // 5. Skapa meddelandet. Konstruktorn kastar DomainException om texten saknas eller är längre än 200 tecken
        //    (US-4.1, andra kriteriet, och MB-5). Vem som skickar kommer från token och tiden från servern.
        var message = new PassengerMessage(departure.Id, user.Id, request.Text ?? "", utcNow, visibleUntil);

        // Först här sparas något.
        await _messages.AddAsync(message);

        return new SentPassengerMessage(message.Id, message.VisibleUntil, departure.PublicCode);
    }

    // Räknar ut tidpunkten som meddelandet visas till.
    // Ett meddelande visas aldrig längre än till ankomsten: när fartyget har kommit fram finns ingen kvar att läsa det.
    // Väljer skiftledaren två timmar när en timme återstår blir det alltså en timme.
    public static DateTime VisibleUntil(MessageDuration duration, DateTime utcNow, DateTime arrivesAt)
    {
        // "switch" väljer ett värde beroende på vilket alternativ som kom in.
        var wanted = duration switch
        {
            MessageDuration.ThirtyMinutes => utcNow.AddMinutes(30),
            MessageDuration.OneHour => utcNow.AddHours(1),
            MessageDuration.TwoHours => utcNow.AddHours(2),
            MessageDuration.UntilArrival => arrivesAt,
            // Ett tal som inte motsvarar något av valen, t.ex. 99. Det är ett fel i anropet.
            _ => throw new DomainException(DurationRequired)
        };

        return wanted < arrivesAt ? wanted : arrivesAt;
    }
}
