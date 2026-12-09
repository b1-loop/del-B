using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Infrastructure.Security;

namespace Serviceloggen.IntegrationTests;

// Testar att API:t kontrollerar token i varje anrop. Testerna går mot GET /api/auth/me,
// som inte har något eget [Authorize]. Att den ändå kräver inloggning visar att regeln
// "allt kräver inloggning om inget annat sägs" (FallbackPolicy) gäller.
[Collection(ApiCollection.Name)]
public class AuthenticationTests
{
    private readonly ApiFactory _factory;

    public AuthenticationTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Me_WithoutToken_Returns401()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_LoggedInAsShiftLeader_ReturnsRoleAndWorkplaceFromToken()
    {
        // Givet: skiftledaren Anton är inloggad.
        var client = await _factory.CreateClientForAsync("1002");

        var response = await client.GetAsync("/api/auth/me");

        // Så: API:t vet vem han är, vilken roll han har och var han arbetar (US-5.1).
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Anton", body.GetProperty("name").GetString());
        Assert.Equal("ShiftLeader", body.GetProperty("role").GetString());
        Assert.True(body.GetProperty("workplaceId").GetInt32() > 0);
    }

    [Fact]
    public async Task Me_LoggedInAsRouteManager_HasNoWorkplace()
    {
        var client = await _factory.CreateClientForAsync("3001");

        var body = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");

        Assert.Equal("RouteManager", body.GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("workplaceId").ValueKind);
    }

    [Fact]
    public async Task Me_TokenWithRoleChangedToShiftLeader_Returns401()
    {
        // Givet: Ida, som är personal, loggar in och får en riktig token.
        var idasClient = await _factory.CreateClientForAsync("1001");
        var realToken = idasClient.DefaultRequestHeaders.Authorization!.Parameter!;

        // När: hon byter rollen i token till skiftledare och behåller signaturen (MB-1).
        var parts = realToken.Split('.');
        var payload = Base64UrlEncoder.Decode(parts[1]).Replace("\"Staff\"", "\"ShiftLeader\"");
        var forgedToken = $"{parts[0]}.{Base64UrlEncoder.Encode(payload)}.{parts[2]}";

        var response = await GetMeWithTokenAsync(forgedToken);

        // Så: API:t godtar inte token. Rollen går inte att höja genom att ändra i den.
        Assert.Contains("ShiftLeader", payload);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_ExpiredToken_Returns401()
    {
        // Givet: en äkta token, skapad av API:ts egen tjänst med rätt nyckel, men för 13 timmar sedan.
        // Giltighetstiden är 12 timmar, så den gick ut för en timme sedan.
        await using var scope = _factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var user = await users.GetByEmployeeNumberAsync("1002");
        var expiredToken = tokens.CreateToken(user!, DateTime.UtcNow.AddHours(-13)).Value;

        var response = await GetMeWithTokenAsync(expiredToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_TokenSignedWithAnotherKey_Returns401()
    {
        // Givet: någon som känner till utgivare och mottagare (de är inte hemliga)
        // tillverkar en egen admin-token med en egen nyckel.
        await using var scope = _factory.Services.CreateAsyncScope();
        var realSettings = scope.ServiceProvider.GetRequiredService<JwtSettings>();
        var attackerSettings = new JwtSettings
        {
            Key = "angriparens-egen-nyckel-som-inte-ar-var-0123456789",
            Issuer = realSettings.Issuer,
            Audience = realSettings.Audience,
            LifetimeHours = 12,
        };
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var admin = await users.GetByEmployeeNumberAsync("9001");
        var homemadeToken = new JwtTokenService(attackerSettings).CreateToken(admin!, DateTime.UtcNow).Value;

        var response = await GetMeWithTokenAsync(homemadeToken);

        // Så: utan vår nyckel går det inte att tillverka en token som API:t godtar.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Anropar GET /api/auth/me med en viss token i rubriken Authorization.
    private async Task<HttpResponseMessage> GetMeWithTokenAsync(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return await client.GetAsync("/api/auth/me");
    }
}