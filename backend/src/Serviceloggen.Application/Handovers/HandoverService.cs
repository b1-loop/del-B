using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Shifts;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.Application.Handovers;

// Användningsfallen som rör överlämning mellan skift (US-2.1, US-2.2).
// De ligger i en egen klass och inte i IssueService: överlämning är ett eget område med egna regler,
// och en klass som gör en sak är lättare att läsa och testa.
// Som i de andra tjänsterna börjar varje metod med att kontrollera att användaren får göra det hen ber om.
public class HandoverService
{
    // Texten när någon som inte är skiftledare försöker göra något med skift eller överlämningar.
    private const string OnlyShiftLeaders = "Bara skiftledare kan lämna över och kvittera skift.";

    // Samma text oavsett om skiftet saknas eller är någon annans, så att svaret inte avslöjar vilka skift som finns.
    private const string NotYourShift = "Du har inte behörighet att lämna över det här skiftet.";

    // Hur många av de egna överlämningarna som visas. Vyn är till för att se om den senaste är kvitterad,
    // inte för att bläddra i gamla. Fem räcker för de senaste dygnens skift.
    public const int MaxSentHandovers = 5;

    // Samma text oavsett om överlämningen saknas eller är riktad till någon annan.
    private const string NotYourHandover = "Du har inte behörighet att kvittera den här överlämningen.";

    // Texten när ett skift redan är överlämnat. Den är "public" eftersom HandoverRepository använder samma text
    // när databasen stoppar en andra överlämning som kom i exakt samma ögonblick som den första.
    public const string AlreadyHandedOver = "Skiftet är redan överlämnat.";

    private readonly IShiftRepository _shifts;
    private readonly IHandoverRepository _handovers;
    private readonly IIssueRepository _issues;

    // Tjänsten behöver tre kontrakt: skiften (vems skift är det, och vilket kommer sedan?),
    // överlämningarna (finns det redan en, och spara den nya) och problemen (vilka är öppna?).
    public HandoverService(IShiftRepository shifts, IHandoverRepository handovers, IIssueRepository issues)
    {
        _shifts = shifts;
        _handovers = handovers;
        _issues = issues;
    }

    // Lämnar över ett skift till nästa (US-2.1) och svarar med överlämningens id.
    // Alla öppna problem på arbetsplatsen följer med. Användaren kan inte välja bort något (KF-7).
    public async Task<int> HandOverAsync(CurrentUser user, int shiftId, HandOverRequest request, DateTime utcNow)
    {
        // 1. Bara skiftledare lämnar över (behörighetsmatrisen). Rollen står i token.
        if (user.Role != UserRole.ShiftLeader)
        {
            throw new ForbiddenException(OnlyShiftLeaders);
        }

        // 2. Är det användarens eget skift? Att vara skiftledare på samma arbetsplats räcker inte:
        //    det är den som står som skiftledare på just det här skiftet som får lämna över det (UC-3, felflöde 4a).
        //    Ett skift som inte finns ger samma nej som någon annans.
        var shift = await _shifts.GetByIdAsync(shiftId);
        if (shift is null || shift.ShiftLeaderId != user.Id)
        {
            throw new ForbiddenException(NotYourShift);
        }

        // 3. Pågår skiftet? Ett skift som har slutat eller inte har börjat kan inte lämnas över (beslut 45).
        //    Frågan ställs till entiteten, som äger regeln för när ett skift pågår.
        if (!shift.IsOngoingAt(utcNow))
        {
            throw new DomainException("Skiftet pågår inte just nu. Bara ett pågående skift kan lämnas över.");
        }

        // 4. Ett skift lämnas över en gång. Då finns det en enda tid för överlämningen,
        //    och mätvärdet "kvitterad inom 30 minuter" går att räkna på.
        if (await _handovers.ExistsForShiftAsync(shiftId))
        {
            throw new DomainException(AlreadyHandedOver);
        }

        // 5. Alla öppna problem på arbetsplatsen följer med. Listan hämtas här och kommer aldrig från anropet,
        //    så det finns inget sätt att lämna ute ett problem, inte ens med ett anrop förbi appen (KF-7).
        //    Finns inga öppna problem blir listan tom, och då räcker kommentaren (US-2.1, tredje kriteriet).
        var openIssues = await _issues.GetOpenByWorkplaceAsync(shift.WorkplaceId);
        var openIssueIds = openIssues.Select(issue => issue.Id);

        // 6. Mottagaren är nästa skift på arbetsplatsen: det som börjar när det här slutar, eller närmast därefter.
        //    Är inget nästa skift inlagt blir svaret null, och överlämningen sparas ändå (UC-3, felflöde 5a).
        var nextShiftId = await _shifts.GetNextShiftIdAsync(shift.WorkplaceId, shift.EndsAt);

        // 7. Skapa överlämningen. Konstruktorn kräver en kommentar och kastar DomainException om den saknas.
        //    Vem som lämnar över kommer från token och tiden från servern.
        var handover = new Handover(shiftId, nextShiftId, user.Id, request.Comment ?? "", utcNow, openIssueIds);

        // Först här sparas något: överlämningen och listan med problem, i en transaktion.
        await _handovers.AddAsync(handover);

        return handover.Id;
    }

    // Hämtar överlämningarna som väntar på att användaren ska kvittera dem (US-2.2, UC-4 steg 1 och 2).
    // En tom lista betyder att inget väntar. Det är inget fel.
    // Kastar ForbiddenException för alla andra roller än skiftledare (behörighetsmatrisen: bara skiftledare kvitterar).
    // Varje överlämning märks som försenad om den har väntat i mer än 30 minuter (US-2.3). Därför behövs klockan.
    public async Task<IReadOnlyList<HandoverDetails>> GetPendingAsync(CurrentUser user, DateTime utcNow)
    {
        // Rollen står i token, så kontrollen kräver ingen fråga till databasen.
        if (user.Role != UserRole.ShiftLeader)
        {
            throw new ForbiddenException(OnlyShiftLeaders);
        }

        // Vem frågan gäller kommer från token. Anropet har inget id att byta ut,
        // så ingen kan be om någon annans överlämningar.
        var pending = await _handovers.GetPendingForAsync(user.Id, user.WorkplaceId);

        return MarkOverdue(pending, utcNow);
    }

    // Hämtar användarens egna senaste överlämningar, nyast först (US-2.2, andra kriteriet).
    // Där ser den som lämnade över om överlämningen är kvitterad, av vem och när.
    // Listan hänger inte på att skiftet pågår: den som lämnade över vid skiftets slut ska kunna se
    // kvitteringen även efter att skiftet är över.
    // Kastar ForbiddenException för alla andra roller än skiftledare.
    // Även här märks en överlämning som försenad om mottagaren inte har kvitterat den efter 30 minuter.
    public async Task<IReadOnlyList<HandoverDetails>> GetSentAsync(CurrentUser user, DateTime utcNow)
    {
        if (user.Role != UserRole.ShiftLeader)
        {
            throw new ForbiddenException(OnlyShiftLeaders);
        }

        // Vems överlämningar det gäller kommer från token. Anropet har inget id att byta ut.
        var sent = await _handovers.GetSentByAsync(user.Id, MaxSentHandovers);

        return MarkOverdue(sent, utcNow);
    }

    // Fyller i IsOverdue på varje överlämning i listan, med regeln i HandoverReminder.
    // "with" skapar en kopia av en record där bara det angivna värdet är ändrat. Originalet rörs inte.
    private static IReadOnlyList<HandoverDetails> MarkOverdue(IReadOnlyList<HandoverDetails> handovers, DateTime utcNow)
    {
        return handovers
            .Select(handover => handover with
            {
                IsOverdue = HandoverReminder.IsOverdue(handover.HandedOverAt, handover.AcknowledgedAt, utcNow)
            })
            .ToList();
    }

    // Kvitterar en överlämning: sparar att användaren har läst den, och när (US-2.2, första kriteriet).
    // Det går bra när som helst efter överlämningen, även innan det egna skiftet har börjat (beslut 48).
    public async Task AcknowledgeAsync(CurrentUser user, int handoverId, DateTime utcNow)
    {
        // 1. Bara skiftledare kvitterar (behörighetsmatrisen). Rollen står i token.
        if (user.Role != UserRole.ShiftLeader)
        {
            throw new ForbiddenException(OnlyShiftLeaders);
        }

        // 2. Är överlämningen riktad till användaren? Repositoryt svarar bara med den i så fall.
        //    En överlämning som inte finns ger samma nej som en som är till någon annan.
        var handover = await _handovers.GetAddressedToAsync(handoverId, user.Id, user.WorkplaceId);
        if (handover is null)
        {
            throw new ForbiddenException(NotYourHandover);
        }

        // 3. Entiteten äger regeln för själva kvitteringen: den första gäller, och ingen kvitterar sin egen.
        //    Bryts en regel kastar den DomainException, och ingenting sparas.
        //    Vem som kvitterar kommer från token och tiden från servern.
        handover.Acknowledge(user.Id, utcNow);

        // 4. Först här sparas något.
        await _handovers.SaveChangesAsync();
    }

    // Hämtar skiftet som användaren har just nu (UC-3, förvillkoret "har ett pågående skift").
    // Svaret är null om skiftledaren inte har något skift vid tidpunkten. Det är inget fel:
    // hen är ledig, eller skiftet har redan slutat.
    // Kastar ForbiddenException för alla andra roller än skiftledare (behörighetsmatrisen i Del A).
    // "utcNow" skickas in i stället för att läsas från klockan här, så att metoden går att testa med en fast tid.
    public async Task<OngoingShift?> GetMyShiftAsync(CurrentUser user, DateTime utcNow)
    {
        // Rollen står i token, så kontrollen kräver ingen fråga till databasen.
        if (user.Role != UserRole.ShiftLeader)
        {
            throw new ForbiddenException(OnlyShiftLeaders);
        }

        // Vems skift det gäller kommer från token, aldrig från anropet. Det finns inget id att byta ut.
        return await _shifts.GetOngoingForLeaderAsync(user.Id, utcNow);
    }
}
