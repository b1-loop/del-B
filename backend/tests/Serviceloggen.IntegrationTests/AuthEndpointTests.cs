using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Serviceloggen.Application.Abstractions;

namespace Serviceloggen.IntegrationTests;

// Testar POST /api/auth/login genom hela kedjan: HTTP, controller, LoginService, databas och JWT.
// Testerna bevisar acceptanskriterierna i US-5.1 och den del av MB-6 som gäller felmeddelandet.
[Collection(ApiCollection.Name)]
public class AuthEndpointTests
{
    private readonly HttpClient _client;

    public AuthEndpointTests(ApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Login_ValidCredentials_Returns200WithTokenRoleAndWorkplace()
    {
        // Givet: skiftledaren Anton från seed-datan. När: han loggar in med rätt lösenord.
        // PostAsJsonAsync gör om objektet till JSON och skickar det som ett POST-anrop.
        var response = await _client.PostAsJsonAsync("/api/auth/login",
            new { employeeNumber = "1002", password = ApiFactory.TestPassword });

        // Så: svaret är 200 och innehåller det som appen behöver för rätt startvy (US-5.1).
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Anton", body.GetProperty("name").GetString());
        Assert.Equal("ShiftLeader", body.GetProperty("role").GetString());
        Assert.True(body.GetProperty("workplaceId").GetInt32() > 0);

        // Så: token är en riktig JWT med samma roll som i svaret.
        var token = new JsonWebTokenHandler().ReadJsonWebToken(body.GetProperty("accessToken").GetString());
        Assert.Equal("ShiftLeader", token.GetClaim(TokenClaims.Role).Value);
    }

    [Fact]
    public async Task Login_ValidCredentials_DoesNotLeakPasswordHash()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login",
            new { employeeNumber = "1001", password = ApiFactory.TestPassword });

        // Så: svaret innehåller varken hashen eller lösenordet. Det visar att en DTO lämnas ut, inte entiteten.
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("passwordHash", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ApiFactory.TestPassword, text);
    }

    [Fact]
    public async Task Login_WrongPassword_Returns401WithNeutralMessage()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login",
            new { employeeNumber = "1002", password = "fel-losenord" });

        // Så: 401 i formatet ProblemDetails, med texten från US-5.1.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Fel anställningsnummer eller lösenord", body.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Login_UnknownEmployeeNumber_AnswersExactlyLikeWrongPassword()
    {
        // Givet: ett nummer som finns med fel lösenord, och ett nummer som inte finns.
        var wrongPassword = await _client.PostAsJsonAsync("/api/auth/login",
            new { employeeNumber = "1002", password = "fel-losenord" });
        var unknownNumber = await _client.PostAsJsonAsync("/api/auth/login",
            new { employeeNumber = "0000", password = "fel-losenord" });

        // Så: statuskod och innehåll är desamma, så svaret avslöjar inte om numret finns (US-5.1, MB-6).
        // traceId är ett löpnummer som är unikt för varje anrop. Det tas bort före jämförelsen.
        Assert.Equal(wrongPassword.StatusCode, unknownNumber.StatusCode);
        Assert.Equal(await ReadWithoutTraceId(wrongPassword), await ReadWithoutTraceId(unknownNumber));
    }

    [Theory]
    [InlineData("", "nagot-losenord", "EmployeeNumber")]
    [InlineData("1002", "", "Password")]
    public async Task Login_MissingField_Returns400NamingTheField(string employeeNumber, string password, string field)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { employeeNumber, password });

        // Så: 400, och felet pekar ut vilket fält som saknas. Det sköter valideringen på LoginRequest.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("errors").TryGetProperty(field, out _));
    }

    // Läser ett felsvar som en lista av fält, utan traceId, så att två svar går att jämföra.
    private static async Task<string> ReadWithoutTraceId(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var fields = body.EnumerateObject()
            .Where(field => field.Name != "traceId")
            .Select(field => $"{field.Name}={field.Value}");

        return string.Join(";", fields);
    }
}
