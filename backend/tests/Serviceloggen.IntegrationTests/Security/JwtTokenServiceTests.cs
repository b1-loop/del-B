using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Security;

namespace Serviceloggen.IntegrationTests.Security;

// Testar JwtTokenService: att en token innehåller rätt uppgifter och att signaturen skyddar dem.
// Testerna behöver varken API eller databas. De ligger här eftersom klassen hör till Infrastructure,
// som enhetstestprojektet inte refererar till.
public class JwtTokenServiceTests
{
    // En fast tidpunkt, så att testerna ger samma resultat varje gång.
    private static readonly DateTime Now = new(2099, 1, 1, 8, 0, 0, DateTimeKind.Utc);

    // Påhittade inställningar som bara gäller i testerna.
    private static readonly JwtSettings Settings = new()
    {
        Key = "en-pahittad-nyckel-bara-for-tester-0123456789",
        Issuer = "test-utgivare",
        Audience = "test-mottagare",
        LifetimeHours = 12,
    };

    [Fact]
    public void CreateToken_ShiftLeader_ContainsNameRoleAndWorkplace()
    {
        var user = new User("1002", "Anton", UserRole.ShiftLeader, workplaceId: 7, passwordHash: "hash");

        var token = new JwtTokenService(Settings).CreateToken(user, Now);

        // ReadJsonWebToken läser innehållet utan att kontrollera signaturen, precis som vem som helst kan göra.
        var content = new JsonWebTokenHandler().ReadJsonWebToken(token.Value);
        Assert.Equal("Anton", content.GetClaim(TokenClaims.Name).Value);
        Assert.Equal("ShiftLeader", content.GetClaim(TokenClaims.Role).Value);
        Assert.Equal("7", content.GetClaim(TokenClaims.WorkplaceId).Value);

        // Lösenordets hash får aldrig följa med, eftersom innehållet går att läsa.
        Assert.DoesNotContain(content.Claims, claim => claim.Value == "hash");
    }

    [Fact]
    public void CreateToken_RouteManager_HasNoWorkplaceClaim()
    {
        // En ruttansvarig hör inte till en arbetsplats.
        var user = new User("3001", "Sara", UserRole.RouteManager, workplaceId: null, passwordHash: "hash");

        var token = new JwtTokenService(Settings).CreateToken(user, Now);

        var content = new JsonWebTokenHandler().ReadJsonWebToken(token.Value);
        Assert.DoesNotContain(content.Claims, claim => claim.Type == TokenClaims.WorkplaceId);
    }

    [Fact]
    public void CreateToken_Always_ExpiresAfterConfiguredLifetime()
    {
        var user = new User("1001", "Ida", UserRole.Staff, workplaceId: 7, passwordHash: "hash");

        var token = new JwtTokenService(Settings).CreateToken(user, Now);

        // Så: giltighetstiden är tolv timmar, både i svaret och inne i själva token.
        Assert.Equal(Now.AddHours(12), token.ExpiresAt);
        Assert.Equal(Now.AddHours(12), new JsonWebTokenHandler().ReadJsonWebToken(token.Value).ValidTo);
    }

    [Fact]
    public async Task CreateToken_UnchangedToken_PassesSignatureCheck()
    {
        var user = new User("1001", "Ida", UserRole.Staff, workplaceId: 7, passwordHash: "hash");
        var token = new JwtTokenService(Settings).CreateToken(user, Now);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Value, ValidationFor(Settings));

        // Det andra argumentet visas om testet blir rött, så att orsaken syns direkt.
        Assert.True(result.IsValid, result.Exception?.Message);
    }

    [Fact]
    public async Task CreateToken_RoleChangedByHolder_FailsSignatureCheck()
    {
        // Givet: en token för personal.
        var user = new User("1001", "Ida", UserRole.Staff, workplaceId: 7, passwordHash: "hash");
        var token = new JwtTokenService(Settings).CreateToken(user, Now);

        // När: innehavaren byter ut mittendelen (innehållet) mot ett där rollen är skiftledare,
        // men behåller den gamla signaturen. Det här är försöket i MB-1: att ge sig själv en högre roll.
        var parts = token.Value.Split('.');
        var payload = Base64UrlEncoder.Decode(parts[1]).Replace("\"Staff\"", "\"ShiftLeader\"");
        var forged = $"{parts[0]}.{Base64UrlEncoder.Encode(payload)}.{parts[2]}";

        // Så: innehållet är verkligen ändrat, och kontrollen underkänner token.
        Assert.Contains("ShiftLeader", payload);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(forged, ValidationFor(Settings));
        Assert.False(result.IsValid);
        // Så: skälet är just signaturen, inte något annat som utgivare eller mottagare.
        Assert.IsAssignableFrom<SecurityTokenInvalidSignatureException>(result.Exception);
    }

    [Fact]
    public async Task CreateToken_SignedWithAnotherKey_FailsSignatureCheck()
    {
        // Givet: någon utan vår nyckel tillverkar en egen token med rätt utgivare och mottagare.
        var attackerSettings = new JwtSettings
        {
            Key = "angriparens-egen-nyckel-som-inte-ar-var-0123456789",
            Issuer = Settings.Issuer,
            Audience = Settings.Audience,
            LifetimeHours = 12,
        };
        var user = new User("9001", "Admin", UserRole.Admin, workplaceId: null, passwordHash: "hash");
        var token = new JwtTokenService(attackerSettings).CreateToken(user, Now);

        // Så: den går inte igenom kontrollen mot vår nyckel.
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Value, ValidationFor(Settings));
        Assert.False(result.IsValid);
        // Så: skälet är just signaturen, inte något annat som utgivare eller mottagare.
        Assert.IsAssignableFrom<SecurityTokenInvalidSignatureException>(result.Exception);
    }

    [Theory]
    [InlineData("")]
    [InlineData("for-kort-nyckel")]
    public void Constructor_MissingOrShortKey_Throws(string key)
    {
        var settings = new JwtSettings { Key = key, Issuer = "a", Audience = "b", LifetimeHours = 12 };

        // Så: tjänsten vägrar skapas, hellre än att ge ut token med en svag nyckel.
        Assert.Throws<InvalidOperationException>(() => new JwtTokenService(settings));
    }

    // Reglerna för kontrollen: samma nyckel, utgivare och mottagare som token skapades med.
    private static TokenValidationParameters ValidationFor(JwtSettings settings)
    {
        return new TokenValidationParameters
        {
            IssuerSigningKey = new SymmetricSecurityKey(settings.GetKeyBytes()),
            ValidIssuer = settings.Issuer,
            ValidAudience = settings.Audience,

            // Testerna använder en fast tidpunkt som inte är i dag. Tidskontrollen stängs därför av här,
            // så att testerna bara prövar signaturen. Giltighetstiden har ett eget test ovanför.
            // I API:t är tidskontrollen alltid påslagen.
            ValidateLifetime = false,
        };
    }
}
