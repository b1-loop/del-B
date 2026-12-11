using Microsoft.EntityFrameworkCore;
using Npgsql;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Admin;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Repositories;

// Admin-delens frågor om användare, med EF Core. Uppfyller kontraktet IAdminUserRepository.
// Här finns inga regler. Vem som får, och vilka användare som går att lägga in, avgörs i AdminUserService.
public class AdminUserRepository : IAdminUserRepository
{
    private readonly AppDbContext _db;

    public AdminUserRepository(AppDbContext db)
    {
        _db = db;
    }

    // Alla användare med arbetsplatsens namn, i ordning efter anställningsnummer.
    // Frågan väljer ut precis de kolumner som listan visar. Hashen hämtas aldrig ur databasen här.
    // "into found" och "DefaultIfEmpty" är hur man skriver LEFT JOIN: ruttansvarig och admin har ingen
    // arbetsplats och ska ändå komma med, med tomt namn på arbetsplatsen.
    public async Task<IReadOnlyList<AdminUser>> GetUsersAsync()
    {
        return await (
            from user in _db.Users
            join workplace in _db.Workplaces on user.WorkplaceId equals (int?)workplace.Id into found
            from workplace in found.DefaultIfEmpty()
            orderby user.EmployeeNumber
            select new AdminUser(user.Id, user.EmployeeNumber, user.Name, user.Role, workplace != null ? workplace.Name : null))
            .ToListAsync();
    }

    // Alla arbetsplatser, fartyg och terminaler, i namnordning.
    public async Task<IReadOnlyList<AdminWorkplace>> GetWorkplacesAsync()
    {
        return await Workplaces(onlyWorkplaceId: null).ToListAsync();
    }

    // En arbetsplats, eller null om den inte finns.
    public async Task<AdminWorkplace?> GetWorkplaceAsync(int workplaceId)
    {
        return await Workplaces(onlyWorkplaceId: workplaceId).SingleOrDefaultAsync();
    }

    // AnyAsync frågar bara "finns det någon rad?" och hämtar ingen användare.
    public async Task<bool> EmployeeNumberExistsAsync(string employeeNumber)
    {
        return await _db.Users.AnyAsync(user => user.EmployeeNumber == employeeNumber);
    }

    // Sparar en ny användare. När SaveChangesAsync är klar har databasen gett användaren dess id.
    // Tjänsten har redan frågat om numret är ledigt, men mellan frågan och sparandet kan ett annat anrop
    // ha hunnit före. Då säger databasens unika index nej, och det görs om till samma 409 som i tjänsten.
    // Det är indexet som är den riktiga garantin. Frågan i tjänsten finns för att ge ett snabbt och tydligt svar.
    public async Task AddAsync(User user)
    {
        _db.Users.Add(user);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Användaren som inte gick att spara släpps, så att den inte följer med om något annat sparas i samma anrop.
            _db.Entry(user).State = EntityState.Detached;

            throw new ConflictException(AdminUserService.EmployeeNumberTaken);
        }
    }

    // Grundfrågan som de två metoderna om arbetsplatser delar. Villkoret och sorteringen står före
    // "select new AdminWorkplace(...)", av samma skäl som i AdminDepartureRepository:
    // när läsmodellen väl är byggd går det inte längre att filtrera i databasen.
    private IQueryable<AdminWorkplace> Workplaces(int? onlyWorkplaceId)
    {
        return
            from workplace in _db.Workplaces
            where onlyWorkplaceId == null || workplace.Id == onlyWorkplaceId
            orderby workplace.Name
            select new AdminWorkplace(workplace.Id, workplace.Name, workplace.Type);
    }
}
