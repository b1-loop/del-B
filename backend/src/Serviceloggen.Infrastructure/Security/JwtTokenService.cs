using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Security;

// Skapar signerade JWT. Uppfyller kontraktet ITokenService från Application.
// Klassen ligger i Infrastructure, eftersom den använder ett bibliotek och den hemliga nyckeln.
public class JwtTokenService : ITokenService
{
    private readonly JwtSettings _settings;

    public JwtTokenService(JwtSettings settings)
    {
        // Stoppar direkt om nyckeln saknas eller är för kort, i stället för att ge ut svaga token.
        settings.EnsureValid();
        _settings = settings;
    }

    public AccessToken CreateToken(User user, DateTime utcNow)
    {
        // Uppgifterna (claims) som ska stå i token. De går att läsa för vem som helst som har token,
        // så här läggs bara det som appen behöver och aldrig något hemligt.
        var claims = new List<Claim>
        {
            new(TokenClaims.UserId, user.Id.ToString()),
            new(TokenClaims.Name, user.Name),
            new(TokenClaims.Role, user.Role.ToString()),
        };

        // Arbetsplatsen finns bara för personal och skiftledare.
        // "is int workplaceId" kontrollerar att värdet finns och lägger det i en variabel i samma steg.
        if (user.WorkplaceId is int workplaceId)
        {
            claims.Add(new Claim(TokenClaims.WorkplaceId, workplaceId.ToString()));
        }

        var expiresAt = utcNow.AddHours(_settings.LifetimeHours);

        // Beskrivningen av token: vad som står i den, vem som gav ut den, hur länge den gäller
        // och hur den signeras.
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = _settings.Issuer,
            Audience = _settings.Audience,
            IssuedAt = utcNow,
            NotBefore = utcNow,
            Expires = expiresAt,

            // Signaturen räknas ut från innehållet och den hemliga nyckeln (HMAC-SHA256).
            // Ändrar någon innehållet stämmer signaturen inte längre, och utan nyckeln går den inte att räkna om.
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(_settings.GetKeyBytes()),
                SecurityAlgorithms.HmacSha256),
        };

        // Biblioteket bygger själva textsträngen: tre delar med punkt emellan (huvud, innehåll, signatur).
        var token = new JsonWebTokenHandler().CreateToken(descriptor);

        return new AccessToken(token, expiresAt);
    }
}
