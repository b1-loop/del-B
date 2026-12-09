using System.Net;

namespace Serviceloggen.IntegrationTests;

// Testar GET /api/health genom hela API:t.
// Testet finns för att bevisa att appen startar och att kedjan från HTTP-anrop
// till controller fungerar.

// Klassen hör till samlingen "Api" och delar därför API och databas med de andra testklasserna. Se ApiCollection.
[Collection(ApiCollection.Name)]
public class HealthEndpointTests
{
    // Klienten som skickar anrop till API:t i minnet. Den öppnar ingen riktig port.
    private readonly HttpClient _client;

    // xUnit skickar in fabriken i konstruktorn. Vi ber den om en klient som är kopplad till vårt API.
    public HealthEndpointTests(ApiFactory factory)
    {
        _client = factory.CreateClient();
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
