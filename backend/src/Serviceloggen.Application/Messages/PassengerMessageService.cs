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

    // Texterna för listan och borttagningen (US-4.3). De följer samma mönster som de två ovan:
    // fel roll får veta det, och en avgång eller ett meddelande som inte är ens eget ger samma svar som ett som inte finns.
    public const string OnlyShiftLeadersManage = "Bara skiftledare får se och ta bort meddelanden till passagerarna.";
    public const string NotYourMessages = "Du har inte behörighet till meddelandena för den här avgången.";
    public const string NotYourMessage = "Du har inte behörighet att ta bort det här meddelandet.";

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

    // Hämtar avgångens aktiva meddelanden åt skiftledaren, nyast först (US-4.3, beslut 77).
    // Det är samma meddelanden som passagerarna ser just nu, men med id och sluttid, så att ett av dem kan tas bort.
    public async Task<IReadOnlyList<ActiveMessageItem>> GetActiveAsync(CurrentUser user, int departureId, DateTime utcNow)
    {
        // 1. Bara skiftledare (behörighetsmatrisen).
        if (user.Role != UserRole.ShiftLeader)
        {
            throw new ForbiddenException(OnlyShiftLeadersManage);
        }

        // 2. Bara det egna fartygets avgång. En avgång som inte finns ger samma nej.
        var departure = await _messages.GetDepartureAsync(departureId);
        if (departure is null || departure.ShipId != user.WorkplaceId)
        {
            throw new ForbiddenException(NotYourMessages);
        }

        // 3. Samma regel som på passagerarsidan avgör vad som är aktivt: entitetens IsVisibleAt.
        var all = await _messages.GetByDepartureAsync(departure.Id);

        return all
            .Where(message => message.IsVisibleAt(utcNow))
            .OrderByDescending(message => message.CreatedAt)
            .ThenByDescending(message => message.Id)
            .Select(message => new ActiveMessageItem(message.Id, message.Text, message.CreatedAt, message.VisibleUntil))
            .ToList();
    }

    // Tar bort ett meddelande från passagerarsidan (US-4.3, UC-6 flöde 4a).
    // Vilken skiftledare som helst på fartyget får ta bort, inte bara den som skickade:
    // nästa skift måste kunna rätta något som inte längre stämmer (behörighetsmatrisen: "eget fartyg").
    public async Task RemoveAsync(CurrentUser user, int messageId)
    {
        // 1. Bara skiftledare.
        if (user.Role != UserRole.ShiftLeader)
        {
            throw new ForbiddenException(OnlyShiftLeadersManage);
        }

        // 2. Finns meddelandet, och hör det till en avgång på skiftledarens eget fartyg?
        //    Meddelandet pekar på en avgång, och avgången på ett fartyg. Ett meddelande som inte finns
        //    ger samma nej som ett som hör till ett annat fartyg.
        var message = await _messages.GetByIdAsync(messageId);
        var departure = message is null ? null : await _messages.GetDepartureAsync(message.DepartureId);
        if (message is null || departure is null || departure.ShipId != user.WorkplaceId)
        {
            throw new ForbiddenException(NotYourMessage);
        }

        // 3. Entiteten märker sig själv som borttagen. Är den redan borttagen händer ingenting,
        //    så två skiftledare som trycker samtidigt får båda ett lyckat svar.
        message.Remove();

        await _messages.SaveChangesAsync();
    }

    // Hämtar det passagerarsidan visar för en avgång (US-4.2, UC-7). Metoden tar ingen användare:
    // sidan kräver ingen inloggning, och koden i adressen är det enda som behövs.
    // Svarar null om koden inte finns. Det är inget fel i appen, så det kastas inget undantag.
    // API:t gör om null till "Avgången hittades inte" (MB-4).
    public async Task<PublicDepartureMessages?> GetForPassengersAsync(string? publicCode, DateTime utcNow)
    {
        // 1. Ser texten ens ut som en kod? Påhittade värden avvisas här, innan databasen tillfrågas.
        //    Svaret är detsamma som för en kod som har rätt form men inte finns.
        if (!Departure.IsPublicCode(publicCode))
        {
            return null;
        }

        // 2. Finns en avgång med koden?
        var departure = await _messages.GetPublicDepartureAsync(publicCode!);
        if (departure is null)
        {
            return null;
        }

        // 3. Bara de meddelanden som är aktiva just nu visas: inte de som har gått ut (US-4.2, andra kriteriet)
        //    och inte de som har tagits bort. Frågan ställs till entiteten, som äger regeln.
        //    Nyast först, som i wireframe V8.
        var all = await _messages.GetByDepartureAsync(departure.Id);
        var visible = all
            .Where(message => message.IsVisibleAt(utcNow))
            .OrderByDescending(message => message.CreatedAt)
            .ThenByDescending(message => message.Id)
            // Här väljs vad som lämnar API:t: texten och tiden. Avsändaren och id-numren följer inte med.
            .Select(message => new PublicMessage(message.Text, message.CreatedAt))
            .ToList();

        return new PublicDepartureMessages(departure.RouteName, departure.DepartsAt, visible);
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
