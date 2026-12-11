using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.Application.Admin;

// Användningsfallet "admin lägger in användare" (#85, behörighetsmatrisen i Del A).
// Tjänsten avgör vem som får, kontrollerar uppgifterna, slumpar lösenordet och sparar bara dess hash.
// Admin får bara det som står här: se användarna och arbetsplatserna och lägga in personal och skiftledare.
public class AdminUserService
{
    public const string OnlyAdmin = "Bara admin får lägga in användare.";
    public const string EmployeeNumberRequired = "Ange ett anställningsnummer.";
    public const string EmployeeNumberFormat = "Anställningsnumret ska vara 4 till 20 siffror.";
    public const string NameRequired = "Ange ett namn.";
    public const string NameTooLong = "Namnet får vara högst 100 tecken.";
    public const string RoleRequired = "Välj en roll.";
    public const string RoleNotAllowed = "Admin kan bara lägga in personal och skiftledare.";
    public const string WorkplaceRequired = "Välj en arbetsplats.";
    public const string EmployeeNumberTaken = "Det finns redan en användare med det anställningsnumret.";

    // Samma gränser som kolumnerna har i databasen (UserConfiguration).
    public const int MinEmployeeNumberLength = 4;
    public const int MaxEmployeeNumberLength = 20;
    public const int MaxNameLength = 100;

    private readonly IAdminUserRepository _users;
    private readonly IPasswordHasher _passwordHasher;

    public AdminUserService(IAdminUserRepository users, IPasswordHasher passwordHasher)
    {
        _users = users;
        _passwordHasher = passwordHasher;
    }

    // Alla användare, så att admin ser vilka konton som finns. Listan har inga lösenord.
    public async Task<IReadOnlyList<AdminUser>> GetUsersAsync(CurrentUser user)
    {
        RequireAdmin(user);

        return await _users.GetUsersAsync();
    }

    // Arbetsplatserna som admin kan välja bland i formuläret.
    public async Task<IReadOnlyList<AdminWorkplace>> GetWorkplacesAsync(CurrentUser user)
    {
        RequireAdmin(user);

        return await _users.GetWorkplacesAsync();
    }

    // Lägger in en ny användare och svarar med användaren och det slumpade lösenordet.
    // Ordningen är densamma som i de andra tjänsterna: först behörighet, sedan reglerna, sist sparas något.
    public async Task<CreatedUser> CreateAsync(CurrentUser user, CreateUserRequest request)
    {
        // 1. Bara admin (behörighetsmatrisen). Rollen står i token.
        RequireAdmin(user);

        // 2. Anställningsnumret: ifyllt, och bara siffror.
        //    Bara siffror gör att "A12" och "a12" aldrig kan bli två olika konton som ser likadana ut.
        var employeeNumber = request.EmployeeNumber?.Trim();
        if (string.IsNullOrEmpty(employeeNumber))
        {
            throw new DomainException(EmployeeNumberRequired);
        }

        // "c is >= '0' and <= '9'" i stället för char.IsDigit, som även släpper igenom siffror ur andra skriftsystem.
        var onlyDigits = employeeNumber.All(character => character is >= '0' and <= '9');
        if (!onlyDigits || employeeNumber.Length < MinEmployeeNumberLength || employeeNumber.Length > MaxEmployeeNumberLength)
        {
            throw new DomainException(EmployeeNumberFormat);
        }

        // 3. Namnet: ifyllt och inte längre än kolumnen i databasen.
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            throw new DomainException(NameRequired);
        }

        if (name.Length > MaxNameLength)
        {
            throw new DomainException(NameTooLong);
        }

        // 4. Rollen: bara personal och skiftledare (beslutat i #85).
        //    Det här är skyddet mot att admin, eller någon som har kommit över admins konto,
        //    skapar fler admin-konton eller en ruttansvarig som ser alla arbetsplatser.
        if (request.Role is null)
        {
            throw new DomainException(RoleRequired);
        }

        if (request.Role is not (UserRole.Staff or UserRole.ShiftLeader))
        {
            throw new DomainException(RoleNotAllowed);
        }

        // 5. Arbetsplatsen: vald, och den ska finnas. Personal och skiftledare ser sin arbetsplats problem,
        //    så ett konto utan arbetsplats hade inte sett någonting.
        if (request.WorkplaceId is null)
        {
            throw new DomainException(WorkplaceRequired);
        }

        var workplace = await _users.GetWorkplaceAsync(request.WorkplaceId.Value);
        if (workplace is null)
        {
            throw new DomainException(WorkplaceRequired);
        }

        // 6. Numret får inte redan finnas. Det är en krock med något som finns, inte ett fel i anropet, alltså 409.
        if (await _users.EmployeeNumberExistsAsync(employeeNumber))
        {
            throw new ConflictException(EmployeeNumberTaken);
        }

        // 7. Lösenordet slumpas här och finns sedan bara på två ställen:
        //    som hash i databasen och i klartext i svaret till admin. Det loggas aldrig.
        var password = TemporaryPassword.Generate();
        var created = new User(employeeNumber, name, request.Role.Value, workplace.Id, _passwordHasher.Hash(password));

        await _users.AddAsync(created);

        return new CreatedUser(new AdminUser(created.Id, created.EmployeeNumber, created.Name, created.Role, workplace.Name), password);
    }

    // Kastar ForbiddenException (403) för alla andra än admin.
    private static void RequireAdmin(CurrentUser user)
    {
        if (user.Role != UserRole.Admin)
        {
            throw new ForbiddenException(OnlyAdmin);
        }
    }
}
