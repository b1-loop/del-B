using System.Text;

namespace Serviceloggen.Infrastructure.Security;

// Inställningarna för JWT. Värdena läses från appens inställningar när den startar.
// Nyckeln är en hemlighet och kommer från user secrets lokalt och en miljövariabel i drift.
// De övriga tre är inte hemliga och står i appsettings.json.
public class JwtSettings
{
    // Kortaste tillåtna nyckel. Signeringen (HMAC-SHA256) kräver minst 256 bitar, alltså 32 byte.
    public const int MinKeyBytes = 32;

    // Den hemliga nyckeln som token signeras med. Den som har nyckeln kan tillverka giltiga token,
    // så den får aldrig hamna i repot.
    public string Key { get; init; } = "";

    // Vem som har gett ut token (vårt API). Kontrolleras när en token tas emot.
    public string Issuer { get; init; } = "";

    // Vem token är avsedd för (vår app). Kontrolleras också när en token tas emot.
    public string Audience { get; init; } = "";

    // Hur många timmar en token gäller.
    public int LifetimeHours { get; init; }

    // Nyckeln som byte, vilket är formen som signeringen arbetar med.
    public byte[] GetKeyBytes() => Encoding.UTF8.GetBytes(Key);

    // Kontrollerar att inställningarna går att använda och säger annars vad som är fel.
    // Anropas när appen startar, så att ett fel märks direkt och inte vid första inloggningen.
    public void EnsureValid()
    {
        if (GetKeyBytes().Length < MinKeyBytes)
        {
            throw new InvalidOperationException(
                $"Inställningen 'Jwt:Key' saknas eller är för kort. Den måste vara minst {MinKeyBytes} tecken. " +
                "Sätt den med user secrets lokalt eller som miljövariabel i drift.");
        }

        if (string.IsNullOrWhiteSpace(Issuer) || string.IsNullOrWhiteSpace(Audience))
        {
            throw new InvalidOperationException("Inställningarna 'Jwt:Issuer' och 'Jwt:Audience' måste anges.");
        }

        if (LifetimeHours <= 0)
        {
            throw new InvalidOperationException("Inställningen 'Jwt:LifetimeHours' måste vara större än noll.");
        }
    }
}
