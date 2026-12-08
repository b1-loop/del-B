using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Domain.Entities;

// En anställd som kan logga in. Varje person har en egen inloggning,
// så att det syns vem som har gjort vad (KF-2, US-5.1).
public class User
{
    // Databasens nyckel.
    public int Id { get; private set; }

    // Anställningsnumret som användaren loggar in med. Det är unikt, vilket databasen garanterar.
    public string EmployeeNumber { get; private set; }

    // Namnet som visas i historiken, t.ex. "Ida".
    public string Name { get; private set; }

    // Rollen avgör vad användaren får göra.
    public UserRole Role { get; private set; }

    // Arbetsplatsen avgör vilka problem användaren ser.
    // "int?" betyder att värdet får saknas: ruttansvarig och admin har ingen arbetsplats.
    public int? WorkplaceId { get; private set; }

    // Lösenordet sparas aldrig, bara en hash av det (ett fingeravtryck som inte går att räkna baklänges).
    public string PasswordHash { get; private set; }

    // Skapar en ny användare och kontrollerar att rollen och arbetsplatsen hör ihop.
    public User(string employeeNumber, string name, UserRole role, int? workplaceId, string passwordHash)
    {
        // De tre texterna måste finnas. Annars går det inte att logga in eller visa vem som gjorde något.
        ArgumentException.ThrowIfNullOrWhiteSpace(employeeNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        // Personal och skiftledare arbetar på en bestämd arbetsplats.
        var roleNeedsWorkplace = role is UserRole.Staff or UserRole.ShiftLeader;

        // Utan arbetsplats skulle de inte se några problem, så det tillåts inte.
        if (roleNeedsWorkplace && workplaceId is null)
        {
            throw new ArgumentException("Personal och skiftledare måste ha en arbetsplats.", nameof(workplaceId));
        }

        // Ruttansvarig och admin hör inte till en arbetsplats. Ett värde här vore ett fel i datan.
        if (!roleNeedsWorkplace && workplaceId is not null)
        {
            throw new ArgumentException("Ruttansvarig och admin ska inte ha en arbetsplats.", nameof(workplaceId));
        }

        EmployeeNumber = employeeNumber.Trim();
        Name = name.Trim();
        Role = role;
        WorkplaceId = workplaceId;
        PasswordHash = passwordHash;
    }
}
