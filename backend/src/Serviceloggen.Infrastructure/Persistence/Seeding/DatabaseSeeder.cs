using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Infrastructure.Persistence.Seeding;

// Fyller en tom databas med påhittad testdata: en rutt, två arbetsplatser, kategorier och testkonton.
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
    // "async Task" betyder att metoden väntar på databasen utan att blockera, se await nedan.
    public async Task SeedAsync(string testPassword)
    {
        // Utan lösenord skulle testkontona inte gå att logga in på.
        ArgumentException.ThrowIfNullOrWhiteSpace(testPassword);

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
