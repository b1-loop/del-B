using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Domain.Entities;

// En anställd som kan logga in. Varje person har en egen inloggning,
// så att det syns vem som har gjort vad (KF-2, US-5.1).
public class User
{
    // Reglerna för låsning vid upprepade felaktiga inloggningar (MB-6):
    // fem misslyckade försök inom 15 minuter låser kontot i 15 minuter.
    // "static readonly" används för tidsvärdena, eftersom TimeSpan inte kan vara "const".
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan FailedLoginWindow = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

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

    // Antal misslyckade inloggningar i det pågående 15-minutersfönstret.
    public int FailedLoginCount { get; private set; }

    // När det första misslyckade försöket i fönstret gjordes, i UTC. Saknas om inga fel har räknats.
    public DateTime? FailedLoginWindowStart { get; private set; }

    // Kontot är låst fram till den här tidpunkten, i UTC. Saknas om kontot aldrig har låsts
    // eller om någon har loggat in efter låsningen.
    public DateTime? LockedUntil { get; private set; }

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

    // Svarar på om kontot är låst vid en viss tidpunkt (MB-6).
    // Låsningen går över av sig själv: när tiden har passerat LockedUntil är kontot öppet igen,
    // utan att någon behöver ändra något i databasen.
    public bool IsLockedAt(DateTime utcNow)
    {
        RequireUtc(utcNow);

        return LockedUntil is not null && utcNow < LockedUntil;
    }

    // Räknar ett misslyckat inloggningsförsök. Det femte inom 15 minuter låser kontot (MB-6).
    public void RegisterFailedLogin(DateTime utcNow)
    {
        RequireUtc(utcNow);

        // Försök medan kontot är låst räknas inte och förlänger inte låsningen.
        // Annars hade någon kunnat hålla en kollega utelåst hur länge som helst genom att fortsätta gissa.
        if (IsLockedAt(utcNow))
        {
            return;
        }

        // Finns inget pågående fönster, eller har det gått mer än 15 minuter sedan det första felet,
        // börjar räkningen om. Gamla fel ska inte ligga kvar och låsa kontot dagar senare.
        var windowHasExpired = FailedLoginWindowStart is null
            || utcNow - FailedLoginWindowStart.Value >= FailedLoginWindow;

        if (windowHasExpired)
        {
            FailedLoginWindowStart = utcNow;
            FailedLoginCount = 0;
        }

        FailedLoginCount++;

        // Vid det femte felet låses kontot. Räknaren nollställs, så att det krävs
        // fem nya fel för att låsa kontot igen när låsningen har gått ut.
        if (FailedLoginCount >= MaxFailedLogins)
        {
            LockedUntil = utcNow.Add(LockoutDuration);
            FailedLoginCount = 0;
            FailedLoginWindowStart = null;
        }
    }

    // Nollställer räknaren efter en lyckad inloggning, så att enstaka felskrivningar
    // under en arbetsdag inte läggs ihop till en låsning.
    public void RegisterSuccessfulLogin()
    {
        FailedLoginCount = 0;
        FailedLoginWindowStart = null;
        LockedUntil = null;
    }

    // Alla tider i systemet är i UTC. Ett annat värde är ett programfel, inte något användaren har gjort.
    private static void RequireUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Tiden måste anges i UTC.", nameof(value));
        }
    }
}
