using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Serviceloggen.IntegrationTests;

// Testar GET /api/health genom hela API:t.
// Testet finns för att bevisa att appen startar och att kedjan från HTTP-anrop
// till controller fungerar. Samma uppställning används sedan för alla integrationstester.

// IClassFixture säger åt xUnit att skapa en WebApplicationFactory en gång
// och dela den mellan alla tester i klassen, så att API:t inte startas om för varje test.
public class HealthEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    // Klienten som skickar anrop till API:t i minnet. Den öppnar ingen riktig port.
    private readonly HttpClient _client;

    // xUnit skickar in fabriken i konstruktorn. Vi ber den om en klient som är kopplad till vårt API.
    public HealthEndpointTests(WebApplicationFactory<Program> factory)
    {
        // API:t vägrar starta utan anslutningssträng. Hälsokontrollen rör aldrig databasen,
        // så testet ger ett påhittat värde och stänger av migrering och seed vid start.
        // UseSetting sätter en inställning bara för den här testkörningen.
        _client = factory
            .WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:Default", "Host=anvands-inte")
                .UseSetting("Database:InitializeOnStartup", "false"))
            .CreateClient();
    }

    // Namnet följer mönstret Metod_Situation_FörväntatResultat, så att en testrapport går att läsa.
    [Fact]
    public async Task Get_Health_ReturnsOkWithStatus()
    {
        // När: vi anropar endpointen. await väntar på svaret utan att blockera.
        var response = await _client.GetAsync("/api/health");

        // Så: statuskoden ska vara 200 OK.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Så: innehållet ska vara exakt den JSON som HealthController lämnar.
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal("{\"status\":\"ok\"}", body);
    }
}
