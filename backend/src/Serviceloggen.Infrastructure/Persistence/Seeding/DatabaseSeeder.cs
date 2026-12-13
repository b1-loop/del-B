using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Infrastructure.Persistence.Seeding;

// Fyller databasen med påhittad testdata. Klassen gör fyra saker:
// 1. Grunddata (rutt, arbetsplatser, kategorier, testkonton) läggs in en gång, i en tom databas.
// 2. Avgångar och skift fylls på runt dagens datum, varje gång appen startar.
// 3. Exempelproblem läggs in en gång, tillsammans med grunddatan.
// 4. Exempelöverlämningar från veckan som gick läggs in en gång, så att mätvärdena har något att räkna på.
// Klassen ligger i Infrastructure, eftersom den arbetar direkt mot databasen.
// All data är påhittad. Inga riktiga namn, fartyg eller kunder förekommer.
public class DatabaseSeeder
{
    // Så många dagar bakåt och framåt från i dag som det ska finnas avgångar och skift.
    // Två dagar bakåt räcker för att det äldsta exempelproblemet (30 timmar) ska ha en avgång att höra till.
    private const int DaysBack = 2;
    private const int DaysAhead = 14;

    // Namnen på rutten och arbetsplatserna i testdatan. Seedern slår upp sina egna rader på namn,
    // aldrig som "det enda fartyget". Annars hade API:t inte startat den dag det finns två fartyg.
    private const string RouteName = "Göteborg–Frederikshavn";
    private const string ShipName = "M/S Nordvåg";
    private const string TerminalName = "Terminal Göteborg";

    // Schemat är tänkt i svensk tid ("skiftet börjar 06:00"), men databasen sparar UTC.
    // Tidszonen håller reda på sommar- och vintertid när vi räknar om.
    private static readonly TimeZoneInfo SwedishTime = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

    private readonly AppDbContext _db;
    private readonly IPasswordHasher _passwordHasher;

    // Dependency injection: klassen säger vad den behöver, och containern skickar in det.
    // Den ber om kontraktet IPasswordHasher och vet inte vilken klass som ligger bakom.
    public DatabaseSeeder(AppDbContext db, IPasswordHasher passwordHasher)
    {
        _db = db;
        _passwordHasher = passwordHasher;
    }

    // Startpunkten. Kan köras hur många gånger som helst: det som redan finns läggs inte in igen.
    // testPassword är lösenordet som alla testkonton får. Det läses från inställningarna
    // av den som anropar, så att inget lösenord står i koden.
    // utcNow är tiden just nu i UTC. Schemat och exempelproblemen räknas från den,
    // så att testdatan ser färsk ut oavsett vilken dag appen startas.
    // "async Task" betyder att metoden väntar på databasen utan att blockera, se await nedan.
    public async Task SeedAsync(string testPassword, DateTime utcNow)
    {
        // Utan lösenord skulle testkontona inte gå att logga in på.
        ArgumentException.ThrowIfNullOrWhiteSpace(testPassword);

        // Alla tider i systemet är i UTC. Entiteterna kontrollerar det också, men här får vi ett tydligare fel.
        if (utcNow.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Tiden måste anges i UTC.", nameof(utcNow));
        }

        // En transaktion gör att allt nedan sparas, eller ingenting.
        // "await using" stänger transaktionen när metoden är klar. Har den inte bekräftats rullas allt tillbaka.
        await using var transaction = await _db.Database.BeginTransactionAsync();

        // Finns det ingen rutt är databasen helt ny.
        var isEmptyDatabase = !await _db.Routes.AnyAsync();

        if (isEmptyDatabase)
        {
            await SeedBaseDataAsync(testPassword);
        }

        // Körs vid varje start och lägger bara till kopplingen om den saknas.
        // En databas som fylldes innan kopplingen fanns får den på så sätt också.
        await EnsureRouteManagerAsync();

        // Körs vid varje start, så att det alltid finns ett pågående skift och kommande avgångar.
        await RefillScheduleAsync(utcNow);

        // Problemen kommer efter schemat, eftersom de på fartyget ska kopplas till en avgång.
        if (isEmptyDatabase)
        {
            await SeedExampleIssuesAsync(utcNow);
            await SeedExampleHandoversAsync(utcNow);
        }

        // Bekräftar transaktionen. Först nu blir ändringarna bestående.
        await transaction.CommitAsync();
    }

    // Del 1: grunddatan som aldrig ändras av sig själv.
    private async Task SeedBaseDataAsync(string testPassword)
    {
        // Omgång 1: rutten. Den måste sparas först, eftersom arbetsplatserna behöver dess id.
        var route = new Route(RouteName);
        _db.Routes.Add(route);
        await _db.SaveChangesAsync();

        // Omgång 2: arbetsplatser och kategorier. Efter SaveChangesAsync ovan har route.Id fått sitt värde.
        var ship = new Workplace(route.Id, WorkplaceType.Ship, ShipName);
        var terminal = new Workplace(route.Id, WorkplaceType.Terminal, TerminalName);
        _db.Workplaces.AddRange(ship, terminal);

        // Kategorierna. Det finns ingen kategori för säkerhet (KF-9), och entiteten vägrar skapa en.
        _db.Categories.AddRange(
            new Category("Hytt"),
            new Category("Butik"),
            new Category("Skyltning"),
            new Category("Wifi"),
            new Category("Restaurang"),
            new Category("Toalett"),
            new Category("Övrigt"));

        await _db.SaveChangesAsync();

        // Omgång 3: testkonton, ett eller flera per roll. Varje arbetsplats har två skiftledare,
        // eftersom den som lämnar över ett skift inte får kvittera själv.
        _db.Users.AddRange(
            CreateUser("1001", "Ida", UserRole.Staff, ship.Id, testPassword),
            CreateUser("1002", "Anton", UserRole.ShiftLeader, ship.Id, testPassword),
            CreateUser("1003", "Maja", UserRole.ShiftLeader, ship.Id, testPassword),
            CreateUser("2001", "Omar", UserRole.Staff, terminal.Id, testPassword),
            CreateUser("2002", "Elsa", UserRole.ShiftLeader, terminal.Id, testPassword),
            CreateUser("2003", "Johan", UserRole.ShiftLeader, terminal.Id, testPassword),
            CreateUser("3001", "Sara", UserRole.RouteManager, workplaceId: null, testPassword),
            CreateUser("9001", "Admin", UserRole.Admin, workplaceId: null, testPassword));

        await _db.SaveChangesAsync();
    }

    // Kopplar den ruttansvariga Sara (3001) till rutten Göteborg–Frederikshavn, om kopplingen inte redan finns (US-5.2).
    // Metoden går att köra hur många gånger som helst med samma resultat.
    private async Task EnsureRouteManagerAsync()
    {
        var routeId = await _db.Routes
            .Where(route => route.Name == RouteName)
            .Select(route => route.Id)
            .SingleAsync();
        var saraId = await _db.Users
            .Where(user => user.EmployeeNumber == "3001")
            .Select(user => user.Id)
            .SingleAsync();

        var alreadyLinked = await _db.RouteManagers
            .AnyAsync(routeManager => routeManager.RouteId == routeId && routeManager.UserId == saraId);

        if (!alreadyLinked)
        {
            _db.RouteManagers.Add(new RouteManager(routeId, saraId));
            await _db.SaveChangesAsync();
        }
    }

    // Del 2: ser till att det finns avgångar och skift från två dagar bakåt till fjorton dagar framåt.
    // Det som redan finns hoppas över, så metoden lägger bara till de dagar som saknas.
    private async Task RefillScheduleAsync(DateTime utcNow)
    {
        // Hämtar arbetsplatserna och skiftledarna ur databasen. Vid en omstart finns de redan där,
        // så metoden kan inte räkna med variabler från SeedBaseDataAsync.
        var ship = await _db.Workplaces.SingleAsync(workplace => workplace.Name == ShipName);
        var terminal = await _db.Workplaces.SingleAsync(workplace => workplace.Name == TerminalName);

        // En uppslagstabell från anställningsnummer till id, t.ex. leaderIds["1002"] ger Antons id.
        var leaderIds = await _db.Users
            .Where(user => user.Role == UserRole.ShiftLeader)
            .ToDictionaryAsync(user => user.EmployeeNumber, user => user.Id);

        // Dagens datum i Sverige. Runt midnatt är det inte samma datum som i UTC.
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, SwedishTime));
        var periodStart = ToUtc(today.AddDays(-DaysBack), hour: 0, minute: 0);

        // Vilka avgångar och skift som redan finns i perioden. HashSet är en samling
        // där det går fort att fråga "finns den här redan?".
        var existingDepartures = (await _db.Departures
                .Where(departure => departure.DepartsAt >= periodStart)
                .Select(departure => departure.DepartsAt)
                .ToListAsync())
            .ToHashSet();

        var existingShifts = (await _db.Shifts
                .Where(shift => shift.StartsAt >= periodStart)
                .Select(shift => new { shift.WorkplaceId, shift.StartsAt })
                .ToListAsync())
            .Select(shift => (shift.WorkplaceId, shift.StartsAt))
            .ToHashSet();

        for (var offset = -DaysBack; offset <= DaysAhead; offset++)
        {
            var day = today.AddDays(offset);
            var nextDay = day.AddDays(1);

            // Två avgångar per dag med samma fartyg: en dagtur 10:30–17:45
            // och en nattur 18:45 som kommer fram 09:15 dagen efter.
            AddDepartureIfMissing(existingDepartures, ship, ToUtc(day, 10, 30), ToUtc(day, 17, 45));
            AddDepartureIfMissing(existingDepartures, ship, ToUtc(day, 18, 45), ToUtc(nextDay, 9, 15));

            // Två skift per dag och arbetsplats: dag 06–18 och natt 18–06.
            // Varje arbetsplats har en skiftledare på dagen och en annan på natten,
            // så att en överlämning alltid går mellan två olika personer.
            AddShiftIfMissing(existingShifts, ship.Id, leaderIds["1002"], ToUtc(day, 6, 0), ToUtc(day, 18, 0));
            AddShiftIfMissing(existingShifts, ship.Id, leaderIds["1003"], ToUtc(day, 18, 0), ToUtc(nextDay, 6, 0));
            AddShiftIfMissing(existingShifts, terminal.Id, leaderIds["2002"], ToUtc(day, 6, 0), ToUtc(day, 18, 0));
            AddShiftIfMissing(existingShifts, terminal.Id, leaderIds["2003"], ToUtc(day, 18, 0), ToUtc(nextDay, 6, 0));
        }

        await _db.SaveChangesAsync();
    }

    // Del 3: exempelproblem. De skapas med samma konstruktor och metoder som resten av appen använder,
    // så testdatan följer samma regler som riktiga problem och får en riktig historik.
    private async Task SeedExampleIssuesAsync(DateTime utcNow)
    {
        var ship = await _db.Workplaces.SingleAsync(workplace => workplace.Name == ShipName);
        var terminal = await _db.Workplaces.SingleAsync(workplace => workplace.Name == TerminalName);

        // Uppslagstabeller, så att vi kan skriva categoryIds["Hytt"] och userIds["1001"] i stället för siffror.
        var categoryIds = await _db.Categories.ToDictionaryAsync(category => category.Name, category => category.Id);
        var userIds = await _db.Users.ToDictionaryAsync(user => user.EmployeeNumber, user => user.Id);
        var ida = userIds["1001"];
        var anton = userIds["1002"];
        var omar = userIds["2001"];

        // Fartyget: ett stängt problem i hytt 7312. Det är skälet till att nästa problem i samma hytt är återkommande.
        // Varje problem på fartyget kopplas till avgången som gällde när det loggades (US-1.7).
        var earlierLockLoggedAt = utcNow.AddHours(-33);
        var earlierLock = new Issue(ship.Id, await FindDepartureIdAsync(ship.Id, earlierLockLoggedAt), categoryIds["Hytt"], ida,
            "Hytt 7312", "Låset på hyttdörren kärvar.", IssueSeverity.Medium, earlierLockLoggedAt);
        earlierLock.Close(anton, IssueStatus.Resolved, "Låset smordes och fungerade vid kontroll.", utcNow.AddHours(-31));

        // Fartyget: samma hytt och kategori igen, alltså ett återkommande problem (KF-6).
        // Det är nyare än butiksproblemet nedanför men ska ändå visas först i listan (US-1.4).
        // Det har också en kommentar i historiken (US-1.5).
        // Svårighetsgraden är Hög: gästen kan inte låsa om sig. Det är fartygets enda öppna problem med Hög,
        // så det ligger överst i listan (S8). De andra öppna har Medel och Låg, så att alla tre märkena syns.
        var lockLoggedAt = utcNow.AddHours(-5);
        var brokenLock = new Issue(ship.Id, await FindDepartureIdAsync(ship.Id, lockLoggedAt), categoryIds["Hytt"], ida,
            "Hytt 7312", "Låset på hyttdörren går inte att låsa inifrån.", IssueSeverity.High, lockLoggedAt);
        brokenLock.MarkAsRecurring();
        brokenLock.AddComment(anton, "Tekniker kallad. Gästen har fått byta hytt.", utcNow.AddHours(-4));

        // Fartyget: två öppna problem utan kommentarer. Butiksproblemet är det äldsta öppna
        // och loggades på en tidigare avgång, så det "följer med" (US-1.4, andra kriteriet).
        var cardLoggedAt = utcNow.AddHours(-26);
        var cardTerminal = new Issue(ship.Id, await FindDepartureIdAsync(ship.Id, cardLoggedAt), categoryIds["Butik"], ida,
            "Butik däck 7", "Kortterminalen i kassa 2 startar om mitt i köp.", IssueSeverity.Medium, cardLoggedAt);

        var coffeeLoggedAt = utcNow.AddHours(-2);
        var coffeeMachine = new Issue(ship.Id, await FindDepartureIdAsync(ship.Id, coffeeLoggedAt), categoryIds["Restaurang"], anton,
            "Café däck 8", "Kaffemaskinen läcker vatten på golvet.", IssueSeverity.Low, coffeeLoggedAt);

        // Fartyget: ett stängt problem. Det ska inte synas bland de öppna, men finnas kvar (KF-4).
        // Anton är skiftledare, och bara skiftledare får stänga (US-1.6).
        var wifiLoggedAt = utcNow.AddHours(-30);
        var loungeWifi = new Issue(ship.Id, await FindDepartureIdAsync(ship.Id, wifiLoggedAt), categoryIds["Wifi"], ida,
            "Lounge däck 9", "Det går inte att ansluta till wifi-nätet.", IssueSeverity.Low, wifiLoggedAt);
        loungeWifi.Close(anton, IssueStatus.Resolved, "Routern startades om. Nätet fungerar igen.", utcNow.AddHours(-28));

        // Fartyget: ett problem i hytt 7312 som stängdes för elva månader sedan. Det finns för arkivet (US-3.3, KF-4):
        // det ska gå att söka fram med perioden "Senaste året" men inte med "Senaste 30 dagarna".
        // Det ligger utanför fönstret på 30 dagar och påverkar därför inte vad som räknas som återkommande (KF-6).
        // Testdatan har inga avgångar så långt tillbaka, så problemet sparas utan avgång.
        var oldLockLoggedAt = utcNow.AddMonths(-11).AddHours(-3);
        var oldLock = new Issue(ship.Id, departureId: null, categoryIds["Hytt"], ida,
            "Hytt 7312", "Hyttdörren går inte att låsa.", IssueSeverity.High, oldLockLoggedAt);
        oldLock.Close(anton, IssueStatus.CannotBeResolvedOnBoard, "Låscylindern är sliten. Ny beställd, byts vid nästa varvsbesök.", utcNow.AddMonths(-11));

        // Terminalen: två öppna problem. De har ingen avgång (US-1.7),
        // och besättningen på fartyget ska inte se dem (US-5.2).
        // Skylten har Hög, eftersom fel avgångstid kan få passagerare att missa båten. Den ligger därför först
        // i terminalens lista, fast handtorken loggades tidigare (S8).
        var wrongSign = new Issue(terminal.Id, departureId: null, categoryIds["Skyltning"], omar,
            "Incheckning fil 3", "Skylten visar fel avgångstid.", IssueSeverity.High, utcNow.AddHours(-4));
        var handDryer = new Issue(terminal.Id, departureId: null, categoryIds["Toalett"], omar,
            "Vänthall plan 1", "Handtorken fungerar inte.", IssueSeverity.Low, utcNow.AddHours(-20));

        // Historiken (händelserna) sparas automatiskt tillsammans med varje problem.
        _db.Issues.AddRange(earlierLock, brokenLock, cardTerminal, coffeeMachine, loungeWifi, oldLock, wrongSign, handDryer);

        // Äldre, stängda problem från ungefär en och två månader tillbaka. De finns för mätvärde 1
        // (andel återkommande problem per månad), som annars bara hade haft en månad att visa.
        // De är stängda och äldre än 30 dagar, och ligger på egna platser. Därför ändrar de varken listorna
        // över öppna problem, mönstervyns senaste 30 dagar eller vad som räknas som återkommande i dag (KF-6).
        // Testdatan har inga avgångar så långt tillbaka, så de sparas utan avgång.
        var elsa = userIds["2002"];

        // Hjälpfunktion: ett problem som loggades för ett antal dagar sedan och stängdes två timmar senare
        // av arbetsplatsens skiftledare. "recurring" sätts på dem som kom tillbaka på samma plats inom 30 dagar.
        // Alla får svårighetsgraden Medel. De är stängda och finns för mätvärdet, där nivån inte spelar någon roll.
        Issue Earlier(Workplace workplace, int reportedBy, int closedBy, string category, string location, string description,
            string closingComment, int daysAgo, bool recurring = false)
        {
            var loggedAt = utcNow.AddDays(-daysAgo);
            var issue = new Issue(workplace.Id, departureId: null, categoryIds[category], reportedBy, location, description, IssueSeverity.Medium, loggedAt);
            if (recurring)
            {
                issue.MarkAsRecurring();
            }

            issue.Close(closedBy, IssueStatus.Resolved, closingComment, loggedAt.AddHours(2));
            return issue;
        }

        _db.Issues.AddRange(
            // Ungefär två månader sedan: sex problem, tre återkommande.
            Earlier(ship, ida, anton, "Hytt", "Hytt 5120", "Duschen dränerar inte.", "Golvbrunnen rensades.", daysAgo: 70),
            Earlier(ship, ida, anton, "Hytt", "Hytt 5120", "Vatten står kvar i duschen igen.", "Golvbrunnen rensades på nytt.", daysAgo: 64, recurring: true),
            Earlier(ship, ida, anton, "Hytt", "Hytt 5120", "Duschen svämmar över.", "Vattenlåset byttes.", daysAgo: 57, recurring: true),
            Earlier(ship, ida, anton, "Restaurang", "Buffé däck 8", "Kyldisken håller inte temperaturen.", "Termostaten justerades.", daysAgo: 60),
            Earlier(terminal, omar, elsa, "Skyltning", "Gate B", "Skärmen vid gaten är svart.", "Skärmen startades om.", daysAgo: 66),
            Earlier(terminal, omar, elsa, "Skyltning", "Gate B", "Skärmen vid gaten är svart igen.", "Strömkabeln byttes.", daysAgo: 59, recurring: true),
            // Ungefär en månad sedan: fyra problem, ett återkommande.
            Earlier(ship, ida, anton, "Wifi", "Bar däck 8", "Nätet tappar anslutningen.", "Accesspunkten startades om.", daysAgo: 40),
            Earlier(ship, ida, anton, "Wifi", "Bar däck 8", "Nätet tappar anslutningen igen.", "Accesspunkten byttes ut.", daysAgo: 35, recurring: true),
            Earlier(ship, ida, anton, "Övrigt", "Lekrum däck 9", "Lampan i taket blinkar.", "Lysröret byttes.", daysAgo: 38),
            Earlier(terminal, omar, elsa, "Toalett", "Vänthall plan 2", "Tvålautomaten är tom.", "Tvål fylldes på.", daysAgo: 33));

        await _db.SaveChangesAsync();
    }

    // Del 4: exempelöverlämningar från veckan som gick, för mätvärde 2 (andel överlämningar som kvitteras inom 30 minuter).
    // De skapas med samma konstruktor och metod som appen använder, så samma regler gäller som för riktiga överlämningar.
    // Alla är kvitterade. Då ligger ingen gammal överlämning och väntar i någons lista.
    // Två av de åtta kvitterades för sent, så att mätvärdet inte blir 100 %. Siffrorna är påhittade.
    private async Task SeedExampleHandoversAsync(DateTime utcNow)
    {
        var ship = await _db.Workplaces.SingleAsync(workplace => workplace.Name == ShipName);
        var terminal = await _db.Workplaces.SingleAsync(workplace => workplace.Name == TerminalName);
        var userIds = await _db.Users.ToDictionaryAsync(user => user.EmployeeNumber, user => user.Id);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, SwedishTime));

        // Varje rad är en överlämning från dagskiftet till nattskiftet: arbetsplats, de två skiftledarna,
        // hur många dagar sedan, hur många minuter det tog innan den kvitterades, och kommentaren.
        // Dagarna ligger före perioden som RefillScheduleAsync fyller på, så skiften här krockar inte med schemat.
        var examples = new (Workplace Workplace, string DayLeader, string NightLeader, int DaysAgo, int MinutesToAcknowledge, string Comment)[]
        {
            (ship, "1002", "1003", 10, 4, "Lugnt skift. Inget särskilt att lämna över."),
            (ship, "1002", "1003", 9, 9, "Kaffemaskinen på däck 8 är lagad. Håll ett öga på den."),
            (ship, "1002", "1003", 8, 12, "Full båt i kväll. Extra personal i buffén från 19."),
            (ship, "1002", "1003", 7, 18, "Tekniker kommer ombord i Frederikshavn för wifi i baren."),
            (ship, "1002", "1003", 6, 25, "Butiken stängde tidigt, kassasystemet uppdaterades."),
            (ship, "1002", "1003", 5, 41, "Lugnt skift. Städningen av däck 9 är klar."),
            (terminal, "2002", "2003", 4, 7, "Gate B fungerar igen efter kabelbytet."),
            (terminal, "2002", "2003", 3, 95, "Sen ankomst i natt. Incheckningen öppnar 30 minuter senare."),
        };

        foreach (var example in examples)
        {
            var day = today.AddDays(-example.DaysAgo);
            var dayLeader = userIds[example.DayLeader];
            var nightLeader = userIds[example.NightLeader];

            // Samma tider som i schemat: dag 06–18 och natt 18–06.
            var dayShift = new Shift(example.Workplace.Id, dayLeader, ToUtc(day, 6, 0), ToUtc(day, 18, 0));
            var nightShift = new Shift(example.Workplace.Id, nightLeader, ToUtc(day, 18, 0), ToUtc(day.AddDays(1), 6, 0));
            _db.Shifts.AddRange(dayShift, nightShift);

            // Skiften sparas först, eftersom överlämningen behöver deras id.
            await _db.SaveChangesAsync();

            // Överlämningen görs tio minuter innan dagskiftet slutar och kvitteras av nattens skiftledare.
            // Inga öppna problem följer med. De här exemplen finns för tiderna, inte för innehållet.
            var handedOverAt = ToUtc(day, 17, 50);
            var handover = new Handover(dayShift.Id, nightShift.Id, dayLeader, example.Comment, handedOverAt, Array.Empty<int>());
            handover.Acknowledge(nightLeader, handedOverAt.AddMinutes(example.MinutesToAcknowledge));
            _db.Handovers.Add(handover);
        }

        await _db.SaveChangesAsync();
    }

    // Hittar avgången som ett problem på fartyget ska höra till: den som pågick vid tidpunkten,
    // eller den senaste som hade gått om fartyget låg i hamn just då.
    private async Task<int> FindDepartureIdAsync(int shipId, DateTime at)
    {
        return await _db.Departures
            .Where(departure => departure.ShipId == shipId && departure.DepartsAt <= at)
            .OrderByDescending(departure => departure.DepartsAt)
            .Select(departure => departure.Id)
            .FirstAsync();
    }

    // Lägger till en avgång om det inte redan finns en med samma avgångstid.
    private void AddDepartureIfMissing(HashSet<DateTime> existing, Workplace ship, DateTime departsAt, DateTime arrivesAt)
    {
        // Add lämnar false om värdet redan fanns i samlingen. Då finns avgången i databasen.
        if (existing.Add(departsAt))
        {
            _db.Departures.Add(new Departure(ship.RouteId, ship.Id, departsAt, arrivesAt, Departure.NewPublicCode()));
        }
    }

    // Lägger till ett skift om arbetsplatsen inte redan har ett som börjar samma tid.
    private void AddShiftIfMissing(
        HashSet<(int WorkplaceId, DateTime StartsAt)> existing,
        int workplaceId,
        int shiftLeaderId,
        DateTime startsAt,
        DateTime endsAt)
    {
        if (existing.Add((workplaceId, startsAt)))
        {
            _db.Shifts.Add(new Shift(workplaceId, shiftLeaderId, startsAt, endsAt));
        }
    }

    // Räknar om ett svenskt klockslag en viss dag till UTC, t.ex. 06:00 svensk vintertid till 05:00 UTC.
    private static DateTime ToUtc(DateOnly day, int hour, int minute)
    {
        return TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(hour, minute)), SwedishTime);
    }

    // Hjälpmetod som skapar en användare med ett hashat lösenord.
    // Hashen räknas ut för varje användare för sig, så att alla får olika hashar fast lösenordet är detsamma.
    private User CreateUser(string employeeNumber, string name, UserRole role, int? workplaceId, string password)
    {
        return new User(employeeNumber, name, role, workplaceId, _passwordHasher.Hash(password));
    }
}
