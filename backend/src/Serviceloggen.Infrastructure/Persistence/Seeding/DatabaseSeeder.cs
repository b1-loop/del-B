using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Infrastructure.Persistence.Seeding;

// Fyller en tom databas med påhittad testdata: en rutt, två arbetsplatser, kategorier, testkonton och exempelproblem.
// Klassen ligger i Infrastructure, eftersom den arbetar direkt mot databasen.
// All data är påhittad. Inga riktiga namn, fartyg eller kunder förekommer.
public class DatabaseSeeder
{
    private readonly AppDbContext _db;
    private readonly IPasswordHasher _passwordHasher;

    // Dependency injection: klassen säger vad den behöver, och containern skickar in det.
    // Den ber om kontraktet IPasswordHasher och vet inte vilken klass som ligger bakom.
    public DatabaseSeeder(AppDbContext db, IPasswordHasher passwordHasher)
    {
        _db = db;
        _passwordHasher = passwordHasher;
    }

    // Lägger in grunddatan om databasen är tom. Kan köras hur många gånger som helst.
    // testPassword är lösenordet som alla testkonton får. Det läses från inställningarna
    // av den som anropar, så att inget lösenord står i koden.
    // utcNow är tiden just nu i UTC. Exempelproblemen får tider som räknas bakåt från den,
    // så att de ser färska ut oavsett vilken dag databasen skapas.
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

        // Finns det redan en rutt är databasen fylld sedan tidigare. Då görs ingenting.
        if (await _db.Routes.AnyAsync())
        {
            return;
        }

        // En transaktion gör att allt nedan sparas, eller ingenting.
        // "await using" stänger transaktionen när metoden är klar. Har den inte bekräftats rullas allt tillbaka.
        await using var transaction = await _db.Database.BeginTransactionAsync();

        // Omgång 1: rutten. Den måste sparas först, eftersom arbetsplatserna behöver dess id.
        var route = new Route("Göteborg–Kiel");
        _db.Routes.Add(route);
        await _db.SaveChangesAsync();

        // Omgång 2: arbetsplatser och kategorier. Efter SaveChangesAsync ovan har route.Id fått sitt värde.
        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Nordvåg");
        var terminal = new Workplace(route.Id, WorkplaceType.Terminal, "Terminal Göteborg");
        _db.Workplaces.AddRange(ship, terminal);

        // Kategorierna. Det finns ingen kategori för säkerhet (KF-9), och entiteten vägrar skapa en.
        // De som exempelproblemen använder sparas i variabler, så att vi kommer åt deras id längre ner.
        var cabin = new Category("Hytt");
        var shop = new Category("Butik");
        var signage = new Category("Skyltning");
        var wifi = new Category("Wifi");
        var restaurant = new Category("Restaurang");
        var toilet = new Category("Toalett");
        _db.Categories.AddRange(cabin, shop, signage, wifi, restaurant, toilet, new Category("Övrigt"));

        await _db.SaveChangesAsync();

        // Omgång 3: testkonton, ett eller flera per roll. Varje arbetsplats har två skiftledare,
        // eftersom den som lämnar över ett skift inte får kvittera själv.
        // De som loggar eller stänger exempelproblem sparas i variabler, av samma skäl som kategorierna.
        var ida = CreateUser("1001", "Ida", UserRole.Staff, ship.Id, testPassword);
        var anton = CreateUser("1002", "Anton", UserRole.ShiftLeader, ship.Id, testPassword);
        var omar = CreateUser("2001", "Omar", UserRole.Staff, terminal.Id, testPassword);
        _db.Users.AddRange(
            ida,
            anton,
            CreateUser("1003", "Maja", UserRole.ShiftLeader, ship.Id, testPassword),
            omar,
            CreateUser("2002", "Elsa", UserRole.ShiftLeader, terminal.Id, testPassword),
            CreateUser("2003", "Johan", UserRole.ShiftLeader, terminal.Id, testPassword),
            CreateUser("3001", "Sara", UserRole.RouteManager, workplaceId: null, testPassword),
            CreateUser("9001", "Admin", UserRole.Admin, workplaceId: null, testPassword));

        await _db.SaveChangesAsync();

        // Omgång 4: exempelproblem. De skapas med samma konstruktor och metoder som resten av appen använder,
        // så testdatan följer samma regler som riktiga problem och får en riktig historik.
        // Avgång (departureId) är null tills vidare, eftersom avgångarna inte finns än.

        // Fartyget: ett öppet problem med en kommentar i historiken (US-1.5).
        var brokenLock = new Issue(ship.Id, departureId: null, cabin.Id, ida.Id,
            "Hytt 7312", "Låset på hyttdörren går inte att låsa inifrån.", utcNow.AddHours(-26));
        brokenLock.AddComment(anton.Id, "Tekniker kallad. Gästen har fått byta hytt.", utcNow.AddHours(-25));

        // Fartyget: två öppna problem utan kommentarer.
        var cardTerminal = new Issue(ship.Id, departureId: null, shop.Id, ida.Id,
            "Butik däck 7", "Kortterminalen i kassa 2 startar om mitt i köp.", utcNow.AddHours(-5));
        var coffeeMachine = new Issue(ship.Id, departureId: null, restaurant.Id, anton.Id,
            "Café däck 8", "Kaffemaskinen läcker vatten på golvet.", utcNow.AddHours(-2));

        // Fartyget: ett stängt problem. Det ska inte synas bland de öppna, men finnas kvar (KF-4).
        // Anton är skiftledare, och bara skiftledare får stänga (US-1.6).
        var loungeWifi = new Issue(ship.Id, departureId: null, wifi.Id, ida.Id,
            "Lounge däck 9", "Det går inte att ansluta till wifi-nätet.", utcNow.AddHours(-30));
        loungeWifi.Close(anton.Id, IssueStatus.Resolved, "Routern startades om. Nätet fungerar igen.", utcNow.AddHours(-28));

        // Terminalen: två öppna problem. Besättningen på fartyget ska inte se dem (US-5.2).
        var wrongSign = new Issue(terminal.Id, departureId: null, signage.Id, omar.Id,
            "Incheckning fil 3", "Skylten visar fel avgångstid.", utcNow.AddHours(-4));
        var handDryer = new Issue(terminal.Id, departureId: null, toilet.Id, omar.Id,
            "Vänthall plan 1", "Handtorken fungerar inte.", utcNow.AddHours(-20));

        // Historiken (händelserna) sparas automatiskt tillsammans med varje problem.
        _db.Issues.AddRange(brokenLock, cardTerminal, coffeeMachine, loungeWifi, wrongSign, handDryer);
        await _db.SaveChangesAsync();

        // Bekräftar transaktionen. Först nu blir ändringarna bestående.
        await transaction.CommitAsync();
    }

    // Hjälpmetod som skapar en användare med ett hashat lösenord.
    // Hashen räknas ut för varje användare för sig, så att alla får olika hashar fast lösenordet är detsamma.
    private User CreateUser(string employeeNumber, string name, UserRole role, int? workplaceId, string password)
    {
        return new User(employeeNumber, name, role, workplaceId, _passwordHasher.Hash(password));
    }
}
