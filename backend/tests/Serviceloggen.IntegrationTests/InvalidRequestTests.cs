using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Serviceloggen.IntegrationTests;

// Testar vad API:t svarar när ett anrop inte går att läsa: trasig JSON, fel datatyp, tom kropp.
// Bakgrunden är säkerhetsgenomgången (docs/sakerhet): standardsvaret från ASP.NET var på engelska
// och skrev ut namn på interna klasser och var i texten tolkningen gick fel.
// Inget av anropen kommer fram till controllern, så inget ändras i databasen.
[Collection(ApiCollection.Name)]
public class InvalidRequestTests
{
    private readonly ApiFactory _factory;

    public InvalidRequestTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Fyra sorters oläsbara kroppar ger samma allmänna svar på svenska, utan några detaljer om insidan.
    [Theory]
    [InlineData("/api/workplaces/1/issues", "{\"categoryId\":\"abc\",\"location\":\"x\",\"description\":\"x\"}")] // text där ett tal ska stå
    [InlineData("/api/workplaces/1/issues", "{\"categoryId\":")] // trasig JSON
    [InlineData("/api/workplaces/1/issues", "")] // tom kropp
    [InlineData("/api/issues/1/close", "{\"status\":\"Finns inte\",\"comment\":\"x\",\"version\":1}")] // status som inte finns
    public async Task UnreadableBody_Returns400InSwedishWithoutInternalDetails(string path, string body)
    {
        var staff = await _factory.CreateClientForAsync("1001");

        var response = await staff.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json"));
        var text = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<JsonElement>(text);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("Anropet gick inte att läsa", problem.GetProperty("title").GetString());
        Assert.Equal("Kontrollera att uppgifterna har rätt format och försök igen.", problem.GetProperty("detail").GetString());

        // Inget om klasser, positioner i texten eller ASP.NET:s egna engelska texter.
        Assert.DoesNotContain("Serviceloggen.", text);
        Assert.DoesNotContain("LineNumber", text);
        Assert.DoesNotContain("could not be converted", text);
        Assert.DoesNotContain("is required", text);
        Assert.False(problem.TryGetProperty("errors", out _), "Svaret ska inte ha några detaljer per fält.");
    }

    // Samma sak för värden i adressen: ett datum som inte är ett datum, och ett id som inte är ett tal.
    [Theory]
    [InlineData("/api/issues/search?workplaceId=1&from=inte-ett-datum")]
    [InlineData("/api/issues/search?workplaceId=abc")]
    public async Task UnreadableQueryValue_Returns400InSwedish(string path)
    {
        var staff = await _factory.CreateClientForAsync("1001");

        var response = await staff.GetAsync(path);
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Anropet gick inte att läsa", JsonSerializer.Deserialize<JsonElement>(text).GetProperty("title").GetString());
        Assert.DoesNotContain("is not valid", text);
    }

    // Ett anrop som går att läsa men saknar ett fält får fortfarande felen per fält, med våra egna svenska texter.
    // Nu är också rubriken på svenska, och densamma som för de andra valideringsfelen.
    [Fact]
    public async Task ReadableBodyBreakingAFieldRule_StillReturnsTheFieldErrors()
    {
        var anonymous = _factory.CreateClient();

        var response = await anonymous.PostAsJsonAsync("/api/auth/login", new { employeeNumber = "1001" });
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Formuläret är inte komplett", problem.GetProperty("title").GetString());
        Assert.Equal("Lösenord måste anges.", problem.GetProperty("errors").GetProperty("Password")[0].GetString());
    }

    // Behörigheten prövas inte för ett anrop som inte går att läsa: svaret blir 400 även för den som inte får stänga.
    // Det är ofarligt, eftersom svaret är detsamma för alla och inte säger något om problemet.
    [Fact]
    public async Task UnreadableBodyFromSomeoneWithoutAccess_GetsTheSameGenericAnswer()
    {
        var staffOnAnotherWorkplace = await _factory.CreateClientForAsync("2001");

        var response = await staffOnAnotherWorkplace.PostAsync("/api/issues/1/close", new StringContent("{\"status\":", Encoding.UTF8, "application/json"));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("Hytt", text);
        Assert.Equal("Anropet gick inte att läsa", JsonSerializer.Deserialize<JsonElement>(text).GetProperty("title").GetString());
    }
}
