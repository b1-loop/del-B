using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace Serviceloggen.IntegrationTests;

// Startar hela API:t i minnet mot en egen PostgreSQL-databas i Docker.
// Klassen finns för att integrationstesterna ska köra mot samma sorts databas som i drift,
// men en som alltid börjar tom och aldrig rör utvecklingsdatabasen.
// Den ärver WebApplicationFactory, som startar API:t, och lägger till databasen.
// IAsyncLifetime är xUnits sätt att låta en klass göra något före och efter testerna.
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Lösenordet som testkontona får i testerna. Det är påhittat och gäller bara
    // i den tillfälliga databasen, som tas bort när testerna är klara.
    public const string TestPassword = "Bara-For-Tester-123";

    // Beskriver containern: samma version av PostgreSQL som i docker-compose.yml.
    // Här startas ingenting än. Det sker i InitializeAsync.
    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder("postgres:17").Build();

    // Körs av xUnit innan första testet. Startar containern och väntar tills databasen svarar.
    public async Task InitializeAsync()
    {
        await _database.StartAsync();
    }

    // Körs när API:t byggs upp, alltså första gången ett test ber om en klient eller en tjänst.
    // Här byter vi ut inställningarna som annars kommer från user secrets eller miljövariabler.
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Containern får en ledig port varje gång, så anslutningssträngen hämtas från den.
        builder.UseSetting("ConnectionStrings:Default", _database.GetConnectionString());

        // API:t migrerar och seedar vid start, precis som i drift. Seeden behöver ett testlösenord.
        builder.UseSetting("Database:InitializeOnStartup", "true");
        builder.UseSetting("Seed:TestPassword", TestPassword);

        // En ny, slumpad JWT-nyckel för varje testkörning. Ingen nyckel behöver då stå i koden,
        // och en token från testerna fungerar aldrig mot något annat API.
        builder.UseSetting("Jwt:Key", Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
    }

    // Körs av xUnit efter sista testet. Stänger först API:t och tar sedan bort containern.
    // WebApplicationFactory har redan en egen DisposeAsync. Därför skrivs den här med gränssnittets namn framför,
    // så att de två inte krockar.
    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
    }
}
