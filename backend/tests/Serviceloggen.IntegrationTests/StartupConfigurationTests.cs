using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Serviceloggen.Application.Abstractions;

namespace Serviceloggen.IntegrationTests;

// Testar att API:t läser sina inställningar rätt när det startar:
// att det vägrar starta utan JWT-nyckel, och att tokentjänsten går att använda när nyckeln finns.
[Collection(ApiCollection.Name)]
public class StartupConfigurationTests
{
    private readonly ApiFactory _factory;

    public StartupConfigurationTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public void Startup_MissingJwtKey_RefusesToStart()
    {
        // Givet: ett API utan JWT-nyckel. Testet bygger en egen fabrik i stället för den delade,
        // eftersom just det här API:t inte ska kunna starta. Databasen stängs av, den hinner aldrig användas.
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Default", "Host=anvands-inte")
            .UseSetting("Database:InitializeOnStartup", "false")
            .UseSetting("Jwt:Key", ""));

        // När: API:t startas, vilket sker när vi ber om en klient.
        // Så: det stannar med ett fel som säger vilken inställning som saknas.
        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("Jwt:Key", exception.Message);
    }

    [Fact]
    public async Task TokenService_WithConfiguredKey_CreatesTokenWithIssuerFromSettings()
    {
        // Givet: det delade API:t, som har en nyckel. Vi ber om kontraktet, inte klassen,
        // så testet visar också att kopplingen i DependencyInjection är rätt.
        await using var scope = _factory.Services.CreateAsyncScope();
        var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var user = await users.GetByEmployeeNumberAsync("1001");

        // När: en token skapas för en användare ur databasen.
        var token = tokens.CreateToken(user!, DateTime.UtcNow);

        // Så: utgivaren och mottagaren kommer från appsettings.json.
        var content = new JsonWebTokenHandler().ReadJsonWebToken(token.Value);
        Assert.Equal("serviceloggen-api", content.Issuer);
        Assert.Contains("serviceloggen-app", content.Audiences);
    }
}