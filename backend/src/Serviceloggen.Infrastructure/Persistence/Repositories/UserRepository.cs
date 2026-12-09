using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Repositories;

// Hämtar användare ur databasen med EF Core. Uppfyller kontraktet IUserRepository från Application.
// Klassen ligger i Infrastructure, eftersom det är det enda lagret som får känna till EF Core.
public class UserRepository : IUserRepository
{
    private readonly AppDbContext _db;

    public UserRepository(AppDbContext db)
    {
        _db = db;
    }

    // SingleOrDefaultAsync lämnar användaren om det finns exakt en, och null om det inte finns någon.
    // Fler än en kan det inte bli, eftersom anställningsnumret har ett unikt index i databasen.
    // EF Core gör om villkoret till SQL med en parameter, så texten som användaren skrev
    // kan aldrig bli en del av SQL-frågan (skydd mot SQL-injektion).
    public async Task<User?> GetByEmployeeNumberAsync(string employeeNumber)
    {
        return await _db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == employeeNumber);
    }

    // EF Core kommer ihåg hur varje hämtad användare såg ut (change tracking). SaveChangesAsync jämför
    // med nuläget och skickar en UPDATE bara för det som har ändrats. Har inget ändrats skickas ingenting.
    public async Task SaveChangesAsync()
    {
        await _db.SaveChangesAsync();
    }
}
