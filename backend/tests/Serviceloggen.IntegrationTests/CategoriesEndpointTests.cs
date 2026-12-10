using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Serviceloggen.IntegrationTests;

// Testar GET /api/categories genom hela kedjan: token, controller och databasen.
[Collection(ApiCollection.Name)]
public class CategoriesEndpointTests
{
    private readonly ApiFactory _factory;

    public CategoriesEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Tekniska planen: alla anställda får läsa kategorierna. En rad per roll i seed-datan:
    // personal, skiftledare, ruttansvarig och admin.
    [Theory]
    [InlineData("1001")]
    [InlineData("1002")]
    [InlineData("3001")]
    [InlineData("9001")]
    public async Task GetCategories_AnyLoggedInRole_Returns200WithTheList(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.GetAsync("/api/categories");

        // Så: svaret är 200 med kategorierna i visningsordning, och varje rad har id och namn.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        var names = list.Select(category => category.GetProperty("name").GetString()).ToList();
        Assert.Equal(new[] { "Hytt", "Butik", "Skyltning", "Wifi", "Restaurang", "Toalett", "Övrigt" }, names);
        Assert.All(list, category => Assert.True(category.GetProperty("id").GetInt32() > 0));
    }

    // US-1.2, andra kriteriet: när kategorilistan öppnas finns ingen kategori som heter "Säkerhet" (KF-9).
    // Testet letar efter ordet i varje kategoris namn, oavsett stora och små bokstäver.
    // Det hittar då även en kategori som "Säkerhetsfrågor".
    // Listan är densamma för alla roller, så testet körs som personal, skiftledare, ruttansvarig och admin.
    [Theory]
    [InlineData("1001")]
    [InlineData("1002")]
    [InlineData("3001")]
    [InlineData("9001")]
    public async Task GetCategories_AnyLoggedInRole_ListNeverMentionsSafety(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.GetAsync("/api/categories");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Svaret läses som JSON och varje namn skrivs ut som vanlig text. I rå JSON kan "ä" stå som en kod (ä),
        // och då hade en sökning efter ordet missat det.
        var list = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.NotEmpty(list);
        Assert.All(list, category =>
        {
            var name = category.GetProperty("name").GetString() ?? "";
            Assert.DoesNotContain("säkerhet", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sakerhet", name, StringComparison.OrdinalIgnoreCase);
        });
    }

    // Utan token går det inte att läsa kategorierna (401).
    [Fact]
    public async Task GetCategories_WithoutToken_Returns401()
    {
        var anonymous = _factory.CreateClient();

        var response = await anonymous.GetAsync("/api/categories");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // KF-9: en kategori kan inte skapas genom API:t. Det finns ingen POST, så svaret är 405,
    // även för en skiftledare, och listan är densamma efteråt.
    [Fact]
    public async Task PostCategory_ShiftLeader_Returns405AndListIsUnchanged()
    {
        var anton = await _factory.CreateClientForAsync("1002");

        var response = await anton.PostAsJsonAsync("/api/categories", new { name = "Säkerhet" });

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        var text = await (await anton.GetAsync("/api/categories")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("Säkerhet", text);
    }
}
