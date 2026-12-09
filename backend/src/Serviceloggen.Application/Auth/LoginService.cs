using Serviceloggen.Application.Abstractions;

namespace Serviceloggen.Application.Auth;

// Användningsfallet "logga in" (US-5.1).
// Klassen ligger i Application, eftersom den beskriver vad systemet gör, inte hur det lagras eller visas.
// Den känner bara till kontrakten och vet varken att användarna ligger i PostgreSQL eller att token är en JWT.
public class LoginService
{
    private readonly IUserRepository _users;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ITokenService _tokens;

    public LoginService(IUserRepository users, IPasswordHasher passwordHasher, ITokenService tokens)
    {
        _users = users;
        _passwordHasher = passwordHasher;
        _tokens = tokens;
    }

    // Försöker logga in. Lämnar en LoginResult om uppgifterna stämmer, annars null.
    // Svaret är detsamma oavsett om numret saknas eller lösenordet är fel,
    // så att den som anropar inte kan avslöja vilket av dem det var (US-5.1, MB-6).
    // utcNow är tiden just nu i UTC och används för tokens giltighetstid.
    public async Task<LoginResult?> LoginAsync(string? employeeNumber, string? password, DateTime utcNow)
    {
        // Saknas något av fälten kan inloggningen aldrig lyckas, så vi frågar inte ens databasen.
        if (string.IsNullOrWhiteSpace(employeeNumber) || string.IsNullOrEmpty(password))
        {
            return null;
        }

        // Mellanslag i kanterna tas bort, t.ex. om mobilens tangentbord lägger till ett efter numret.
        var user = await _users.GetByEmployeeNumberAsync(employeeNumber.Trim());

        if (user is null)
        {
            // Numret finns inte. Vi gör ändå det tunga arbetet med lösenordet och slänger resultatet.
            // Annars hade svaret kommit märkbart snabbare för nummer som inte finns,
            // och då hade svarstiden avslöjat vilka anställningsnummer som är riktiga (MB-6).
            _passwordHasher.Hash(password);
            return null;
        }

        // Jämför lösenordet med den sparade hashen. Lösenordet i klartext sparas aldrig någonstans.
        if (!_passwordHasher.Verify(user.PasswordHash, password))
        {
            return null;
        }

        // Uppgifterna stämmer: skapa en token och svara med det som appen behöver.
        var token = _tokens.CreateToken(user, utcNow);

        return new LoginResult(token.Value, token.ExpiresAt, user.Name, user.Role.ToString(), user.WorkplaceId);
    }
}
