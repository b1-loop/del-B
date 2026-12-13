using FluentValidation;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Workplaces;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.Application.Issues;

// Användningsfallen som rör problem. Varje metod börjar med att kontrollera att användaren
// får göra det hen ber om, och går först därefter till databasen genom ett kontrakt.
// Det är här behörighetsmatrisen från Del A blir kod: kontrollen görs i API:t, aldrig bara i appen.
public class IssueService
{
    private readonly IIssueRepository _issues;
    private readonly WorkplaceAccess _access;
    private readonly IWorkplaceRepository _workplaces;
    private readonly ICategoryRepository _categories;
    private readonly IValidator<LogIssueRequest> _logIssueValidator;
    private readonly IShiftRepository _shifts;
    private readonly IValidator<CorrectIssueRequest> _correctIssueValidator;

    // Det klassen behöver kommer in genom konstruktorn (dependency injection):
    // kontrakten för problem, arbetsplatser och kategorier, regeln för vem som får se och ändra,
    // och validatorn för formuläret "Logga problem". IValidator<T> är FluentValidations kontrakt för en validator.
    // Rättningen (US-1.8) behöver dessutom kontraktet för skift, för regeln "samma skift", och sin egen validator.
    public IssueService(
        IIssueRepository issues,
        WorkplaceAccess access,
        IWorkplaceRepository workplaces,
        ICategoryRepository categories,
        IValidator<LogIssueRequest> logIssueValidator,
        IShiftRepository shifts,
        IValidator<CorrectIssueRequest> correctIssueValidator)
    {
        _shifts = shifts;
        _correctIssueValidator = correctIssueValidator;
        _issues = issues;
        _access = access;
        _workplaces = workplaces;
        _categories = categories;
        _logIssueValidator = logIssueValidator;
    }

    // Loggar ett nytt problem på en arbetsplats (US-1.1, US-1.7) och svarar med problemets id.
    // Ordningen på stegen är viktig: behörigheten avgörs först, och ingenting sparas förrän allt har gått igenom.
    // "utcNow" skickas in i stället för att läsas från klockan här, så att metoden går att testa med en fast tid.
    public async Task<int> LogIssueAsync(CurrentUser user, int workplaceId, LogIssueRequest request, DateTime utcNow)
    {
        // 1. Får användaren logga här? Bara personal och skiftledare på sin egen arbetsplats (MB-3).
        //    Ruttansvarig och admin nekas, även med ett i övrigt korrekt anrop (US-5.2).
        _access.EnsureCanChange(user, workplaceId);

        // 2. Är anropet komplett? ValidateAndThrowAsync kör alla regler och kastar ValidationException
        //    med hela listan av fel om något saknas (US-1.1, andra kriteriet).
        await _logIssueValidator.ValidateAndThrowAsync(request);

        // Efter valideringen finns värdena. Utropstecknen talar om det för kompilatorn, som inte kan veta det själv.
        var categoryId = request.CategoryId!.Value;

        // 3. Finns kategorin? Ett påhittat id i anropet ska ge ett begripligt fel och inte ett databasfel.
        if (!await _categories.ExistsAsync(categoryId))
        {
            throw new DomainException("Välj en kategori som finns i listan.");
        }

        // 4. Pågår en avgång på arbetsplatsen just nu? Då kopplas problemet till den (US-1.1).
        //    En terminal har aldrig någon avgång, och ett fartyg i hamn har ingen pågående.
        //    Då sparas problemet utan avgång (US-1.7). Problemet hör ändå alltid till arbetsplatsen (KF-3).
        var workplace = await _workplaces.GetOverviewAsync(workplaceId, utcNow);
        if (workplace is null)
        {
            // Kan bara hända om token pekar på en arbetsplats som inte finns. Det är ett fel i datan, inte hos användaren.
            throw new InvalidOperationException($"Arbetsplats {workplaceId} finns i token men inte i databasen.");
        }

        // 5. Skapa problemet. Konstruktorn sätter status Öppen och lägger till händelsen "Skapad".
        //    Vem som loggar kommer från token och tiden från servern, aldrig från anropet.
        var issue = new Issue(
            workplaceId,
            workplace.OngoingDeparture?.Id,
            categoryId,
            createdById: user.Id,
            request.Location!,
            request.Description!,
            // Svårighetsgraden är användarens val (S3). Validatorn i steg 2 har redan kontrollerat att den finns.
            request.Severity!.Value,
            utcNow);

        // 6. Är samma problem redan öppet? Då sparas ingenting, och användaren får se det befintliga (US-1.3).
        //    Kandidaterna är de öppna problemen på samma arbetsplats i samma kategori. Om någon av dem är
        //    på samma plats avgör Issue, så att "hytt  7312" och "Hytt 7312" räknas som samma.
        //    Kontrollen hoppas över när användaren redan har sett varningen och valt "Spara ändå".
        //    Den ligger efter behörigheten och valideringen: den som inte får logga här får aldrig veta
        //    vilka problem som finns (MB-3).
        if (!request.ConfirmDuplicate)
        {
            var openInCategory = await _issues.GetOpenInCategoryAsync(workplaceId, categoryId);

            // FirstOrDefault lämnar det första som uppfyller villkoret, eller null om inget gör det.
            var existing = openInCategory.FirstOrDefault(open => issue.IsAtSameLocationAs(open.Location));
            if (existing is not null)
            {
                throw new DuplicateIssueException(existing);
            }
        }

        // 7. Har samma plats loggats förut? Då märks problemet som återkommande (KF-6).
        //    Kandidaterna är problem på samma arbetsplats och i samma kategori de senaste 30 dagarna.
        //    Om någon av dem är samma plats avgör Issue, som vet att "hytt  7312" och "Hytt 7312" är samma.
        //    Frågan ställs innan det nya problemet sparas, så att det inte hittar sig självt.
        var since = utcNow.AddDays(-Issue.RecurrenceWindowDays);
        var earlierLocations = await _issues.GetLocationsLoggedSinceAsync(workplaceId, categoryId, since);

        // Any svarar sant om minst en av platserna uppfyller villkoret.
        if (earlierLocations.Any(issue.IsAtSameLocationAs))
        {
            issue.MarkAsRecurring();
        }

        await _issues.AddAsync(issue);

        // Databasen har nu delat ut ett id, som den som anropade behöver för att kunna visa problemet.
        return issue.Id;
    }

    // Hämtar de öppna problemen på en arbetsplats (US-1.4).
    // Kastar ForbiddenException om användaren inte får se arbetsplatsen (US-5.2, MB-3).
    public async Task<IReadOnlyList<OpenIssueItem>> GetOpenIssuesAsync(CurrentUser user, int workplaceId)
    {
        // Kontrollen kommer först. Blir det nej ställs aldrig någon fråga efter problemen.
        await _access.EnsureCanViewAsync(user, workplaceId);

        return await _issues.GetOpenByWorkplaceAsync(workplaceId);
    }

    // Högsta antalet träffar i en sökning i arkivet. Utan tak hade en tom sökning med perioden "Allt"
    // hämtat hela arkivet på en gång. "public" så att API:t och testerna kan läsa värdet.
    public const int MaxSearchResults = 50;

    // Längsta tillåtna söktext. Samma som den längsta platsen: en längre sökning kan aldrig ge en träff på plats.
    public const int MaxSearchLength = Issue.MaxLocationLength;

    // Söker bland de stängda problemen på en arbetsplats (US-3.3, KF-4).
    // "query" är det användaren skrev i sökfältet, och "closedFromUtc" är periodens början (null = allt).
    // Kastar ForbiddenException om användaren inte får se arbetsplatsen. Regeln är densamma som för listan
    // över öppna problem: personal och skiftledare sin egen arbetsplats, ruttansvarig sina rutter (US-5.2, MB-3).
    public async Task<IReadOnlyList<ClosedIssueItem>> SearchClosedIssuesAsync(CurrentUser user, int workplaceId, string? query, DateTime? closedFromUtc)
    {
        // Kontrollen kommer först. Blir det nej ställs aldrig någon fråga till arkivet.
        await _access.EnsureCanViewAsync(user, workplaceId);

        // "??" ger en tom text om ingen söktext skickades med. Trim tar bort mellanslag i början och slutet.
        var text = (query ?? string.Empty).Trim();
        if (text.Length > MaxSearchLength)
        {
            throw new DomainException($"Sökningen får vara högst {MaxSearchLength} tecken.");
        }

        // Delar söktexten i ord vid mellanslag, tabbar och radbrytningar. Tomma bitar tas bort,
        // så att "hytt  7312" med två mellanslag blir samma två ord som "hytt 7312".
        // En tom söktext ger en tom lista, och då visas allt som stängdes under perioden.
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        return await _issues.SearchClosedAsync(workplaceId, words, closedFromUtc, MaxSearchResults);
    }

    // Samma text oavsett om problemet saknas eller hör till en annan arbetsplats,
    // så att svaret inte avslöjar vilka problem som finns (MB-3, beslut 35).
    private const string IssueNotAllowed = "Du har inte behörighet att se det här problemet.";

    // Hämtar ett problem med sin historik (wireframe V4).
    // Kastar ForbiddenException om problemet hör till en arbetsplats som användaren inte får se,
    // eller om det inte finns alls (MB-3).
    public async Task<IssueDetails> GetIssueAsync(CurrentUser user, int issueId, DateTime utcNow)
    {
        // Här måste problemet hämtas först: det är problemet som säger vilken arbetsplats det hör till.
        // Det hämtade lämnas inte ut förrän kontrollen nedanför har gått igenom.
        var issue = await _issues.GetDetailsAsync(issueId);

        // Ett problem som inte finns ger samma nej som ett problem på någon annans arbetsplats.
        if (issue is null)
        {
            throw new ForbiddenException(IssueNotAllowed);
        }

        // Samma regel som för listan över öppna problem: får användaren se arbetsplatsen
        // får hen se problemen på den, annars inte.
        if (!await _access.CanViewAsync(user, issue.WorkplaceId))
        {
            throw new ForbiddenException(IssueNotAllowed);
        }

        // Får användaren rätta problemet just nu (US-1.8)? Svaret följer med, så att appen vet om knappen "Rätta"
        // ska visas. Regeln är densamma som när rättningen skickas in, plus att problemet måste vara öppet.
        // "&&" stannar vid det första nejet, så för ett stängt problem ställs ingen fråga om skift.
        var canCorrect = issue.Status == IssueStatus.Open
            && await CanCorrectAsync(user, issue.WorkplaceId, issue.CreatedById, issue.CreatedAt, utcNow);
        issue = issue with { CanCorrect = canCorrect };

        // Ett problem som inte är återkommande har loggats en gång, och då behövs ingen fråga till databasen.
        if (!issue.IsRecurring)
        {
            return issue;
        }

        // US-3.1, tredje kriteriet: hur många gånger har samma kategori och plats loggats?
        // Fönstret är detsamma som när problemet märktes: 30 dagar bakåt från när det loggades (KF-6).
        // Den övre gränsen är problemets egen tid, så det räknar med sig självt men inte det som loggades senare.
        // Frågan ställs först här, efter behörighetskontrollen, så att den som nekas inte orsakar något arbete.
        var from = issue.CreatedAt.AddDays(-Issue.RecurrenceWindowDays);
        var locations = await _issues.GetLocationsLoggedBetweenAsync(issue.WorkplaceId, issue.CategoryId, from, issue.CreatedAt);

        // Domänen avgör vad som är samma plats: "hytt  7312" och "Hytt 7312" räknas som en.
        var ownLocation = Issue.NormalizeLocation(issue.Location);
        var timesLogged = locations.Count(location => Issue.NormalizeLocation(location) == ownLocation);

        // "with" gör en kopia av läsmodellen där bara TimesLogged är utbytt. En record ändras aldrig på plats.
        return issue with { TimesLogged = timesLogged };
    }

    // Samma text oavsett om problemet saknas eller hör till en annan arbetsplats (MB-3, beslut 35).
    private const string CommentNotAllowed = "Du har inte behörighet att kommentera det här problemet.";

    // Lägger till en kommentar på ett öppet problem (US-1.5), t.ex. "tekniker kallad".
    // Bara personal och skiftledare på problemets arbetsplats får kommentera (MB-3).
    public async Task AddCommentAsync(CurrentUser user, int issueId, AddCommentRequest request, DateTime utcNow)
    {
        // 1. Hämta problemet. Det är problemet som säger vilken arbetsplats det hör till.
        var issue = await _issues.GetByIdAsync(issueId);

        // 2. Får användaren ändra på den arbetsplatsen? Ett problem som inte finns ger samma nej
        //    som ett problem på någon annans arbetsplats, så att svaret inte avslöjar vilka problem som finns.
        //    Kontrollen görs före allt annat, så att den som nekas inte får veta om texten var giltig.
        if (issue is null || !_access.CanChange(user, issue.WorkplaceId))
        {
            throw new ForbiddenException(CommentNotAllowed);
        }

        // 3. Lägg till kommentaren. Reglerna finns i Issue: en tom kommentar eller ett stängt problem
        //    ger DomainException, och då ändras ingenting. Vem och när kommer från token och servern.
        //    "?? """ gör om en saknad text till en tom, som Issue sedan säger nej till.
        issue.AddComment(user.Id, request.Comment ?? "", utcNow);

        // 4. Först här sparas kommentaren.
        await _issues.SaveChangesAsync();
    }

    // Samma text oavsett om problemet saknas, hör till en annan arbetsplats eller om rollen är fel (MB-1, MB-3).
    private const string CloseNotAllowed = "Du har inte behörighet att stänga det här problemet.";

    // Texten när problemet har ändrats sedan användaren hämtade det. Samma text används av repositoryt.
    public const string IssueHasChanged = "Någon annan har ändrat problemet under tiden. Läs det senaste och försök igen.";

    // Stänger ett problem som Åtgärdad eller Kan inte åtgärdas ombord, med en kommentar om vad som gjordes (US-1.6).
    // Bara skiftledaren på problemets arbetsplats får stänga (KF-1, MB-1).
    public async Task CloseIssueAsync(CurrentUser user, int issueId, CloseIssueRequest request, DateTime utcNow)
    {
        // 1. Hämta problemet. Det är problemet som säger vilken arbetsplats det hör till.
        var issue = await _issues.GetByIdAsync(issueId);

        // 2. Får användaren stänga? Kontrollen görs före allt annat, så att personal som skickar anropet direkt
        //    till API:t får 403 utan att få veta om resten av anropet var giltigt (MB-1).
        if (issue is null || !_access.CanClose(user, issue.WorkplaceId))
        {
            throw new ForbiddenException(CloseNotAllowed);
        }

        // 3. Versionen måste finnas med. Utan den går det inte att veta vilken bild av problemet användaren hade.
        if (request.Version is null)
        {
            throw new DomainException("Anropet saknar problemets version.");
        }

        // 4. Tittade användaren på det senaste läget? Varje kommentar och stängning ger problemet en ny version.
        //    Stämmer numren inte har någon annan ändrat problemet under tiden, och då stängs det inte (fjärde kriteriet).
        if (request.Version != issue.Version)
        {
            throw new ConflictException(IssueHasChanged);
        }

        // 5. Stäng. Reglerna finns i Issue: kommentaren krävs, och statusen måste vara en av de två som stänger.
        //    Saknas statusen i anropet skickas Öppen in, som Issue säger nej till med en text om vilka val som finns.
        issue.Close(user.Id, request.Status ?? IssueStatus.Open, request.Comment ?? "", utcNow);

        // 6. Först här sparas stängningen. Har någon hunnit ändra problemet mellan steg 1 och nu
        //    upptäcker databasen det, och repositoryt kastar ConflictException.
        await _issues.SaveChangesAsync();
    }

    // Samma text oavsett om problemet saknas, hör till en annan arbetsplats, loggades av någon annan
    // eller under ett tidigare skift. Svaret avslöjar alltså inte vilka problem som finns (MB-3, MB-7).
    private const string CorrectNotAllowed = "Du har inte behörighet att rätta det här problemet.";

    // Rättar kategori, plats, svårighetsgrad och beskrivning på ett öppet problem (US-1.8, UC-9).
    // Personalen får rätta sitt eget problem så länge skiftet det loggades under pågår.
    // Skiftledaren får rätta alla öppna problem på sin arbetsplats. Alla andra nekas (MB-7).
    public async Task CorrectIssueAsync(CurrentUser user, int issueId, CorrectIssueRequest request, DateTime utcNow)
    {
        // 1. Hämta problemet. Det är problemet som säger vilken arbetsplats det hör till och vem som loggade det.
        var issue = await _issues.GetByIdAsync(issueId);

        // 2. Får användaren rätta just det här problemet? Kontrollen görs före allt annat,
        //    så att den som nekas inte får veta om resten av anropet var giltigt.
        if (issue is null || !await CanCorrectAsync(user, issue.WorkplaceId, issue.CreatedById, issue.CreatedAt, utcNow))
        {
            throw new ForbiddenException(CorrectNotAllowed);
        }

        // 3. Är anropet komplett? Saknas något fält får användaren hela listan av fel (US-1.8, fjärde kriteriet).
        await _correctIssueValidator.ValidateAndThrowAsync(request);

        // 4. Tittade användaren på det senaste läget? Samma kontroll som när ett problem stängs (UC-9, flöde 4c).
        if (request.Version is null)
        {
            throw new DomainException("Anropet saknar problemets version.");
        }

        if (request.Version != issue.Version)
        {
            throw new ConflictException(IssueHasChanged);
        }

        // 5. Finns kategorin? Ett påhittat id ska ge ett begripligt fel och inte ett databasfel.
        var categoryId = request.CategoryId!.Value;
        if (!await _categories.ExistsAsync(categoryId))
        {
            throw new DomainException("Välj en kategori som finns i listan.");
        }

        // 6. Rätta. Reglerna finns i Issue: ett stängt problem ger DomainException, och det som stod förut
        //    sparas i historiken. Vem som rättar kommer från token och tiden från servern.
        //    Kategorin och platsen som stod förut sparas undan här, för steg 8.
        var categoryBefore = issue.CategoryId;
        var locationBefore = issue.Location;
        var changed = issue.Correct(user.Id, categoryId, request.Location!, request.Description!, request.Severity!.Value, utcNow);

        // 7. Ändrades ingenting sparas ingenting (UC-9, flöde 4a). "return" avslutar metoden här.
        if (!changed)
        {
            return;
        }

        // 8. Rättades kategorin eller platsen räknas det om ifall problemet är återkommande (US-1.8, tredje kriteriet).
        //    En rättad svårighetsgrad eller beskrivning ändrar inte var problemet finns, och då behövs ingen fråga.
        if (issue.CategoryId != categoryBefore || issue.Location != locationBefore)
        {
            await RecalculateRecurringAsync(issue);
        }

        // 9. Först här sparas rättningen, tillsammans med markeringen om den ändrades.
        await _issues.SaveChangesAsync();
    }

    // Räknar om ifall ett rättat problem är återkommande (KF-6), med problemets nya kategori och plats.
    // Fönstret är detsamma som om problemet hade loggats rätt från början: 30 dagar bakåt från när det loggades.
    // Det som loggades senare räknas inte, och problemet räknar inte med sig självt.
    // Bara det rättade problemet räknas om. Andra problem behåller sin markering (beslut i docs/beslut.md).
    private async Task RecalculateRecurringAsync(Issue issue)
    {
        var from = issue.CreatedAt.AddDays(-Issue.RecurrenceWindowDays);
        var otherLocations = await _issues.GetOtherLocationsLoggedBetweenAsync(issue.WorkplaceId, issue.CategoryId, from, issue.CreatedAt, issue.Id);

        // Om någon av platserna är samma plats avgör Issue, som vet att "hytt  7312" och "Hytt 7312" är samma.
        if (otherLocations.Any(issue.IsAtSameLocationAs))
        {
            issue.MarkAsRecurring();
        }
        else
        {
            issue.UnmarkAsRecurring();
        }
    }

    // Avgör om användaren får rätta ett problem, enligt behörighetsmatrisen i Del A (S6).
    // Reglerna prövas från den billigaste till den dyraste: först det som står i token,
    // sist det som kräver en fråga till databasen.
    private async Task<bool> CanCorrectAsync(CurrentUser user, int workplaceId, int createdById, DateTime createdAt, DateTime utcNow)
    {
        // Bara personal och skiftledare på problemets arbetsplats. Ruttansvarig och admin nekas här.
        if (!_access.CanChange(user, workplaceId))
        {
            return false;
        }

        // Skiftledaren får rätta alla problem på sin arbetsplats, oavsett vem som loggade och under vilket skift.
        if (user.Role == UserRole.ShiftLeader)
        {
            return true;
        }

        // Personalen får bara rätta det hen själv har loggat.
        if (createdById != user.Id)
        {
            return false;
        }

        // "Samma skift": skiftet som pågick på arbetsplatsen när problemet loggades ska fortfarande pågå.
        // Loggades problemet när inget skift pågick finns inget skift att jämföra med, och då blir det nej.
        var shiftWhenLogged = await _shifts.GetAtAsync(workplaceId, createdAt);
        return shiftWhenLogged is not null && shiftWhenLogged.IsOngoingAt(utcNow);
    }
}
