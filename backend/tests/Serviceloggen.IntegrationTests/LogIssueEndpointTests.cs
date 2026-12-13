using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// Testar POST /api/workplaces/{id}/issues genom hela kedjan: token, controller, IssueService, validering,
// databasen och felhanteringen. Testerna bevisar US-1.1 (logga ett problem), andra kriteriet i MB-3
// (logga på en annan arbetsplats nekas och inget sparas) och "kan inte ändra något" i US-5.2.
//
// De lyckade anropen görs på en egen arbetsplats, "M/S Testlogg", med testkontot 7301. Det har två skäl:
// 1. Andra testklasser räknar och sorterar problemen på seed-datans M/S Nordvåg och ska inte störas.
// 2. Fartyget har en avgång som säkert pågår när testerna körs. Seed-datans tidtabell följer klockan,
//    så M/S Nordvåg ligger i hamn vissa tider på dygnet, och då hade testet inte kunnat visa avgången.
// De nekade anropen görs mot M/S Nordvåg. De sparar ingenting, och det är just det testerna visar.
[Collection(ApiCollection.Name)]
public class LogIssueEndpointTests : IAsyncLifetime
{
    private const string TestRouteName = "Testrutt Logg";
    private const string TestStaffNumber = "7301";

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _testShipId;
    private int _ongoingDepartureId;

    public LogIssueEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets egen rutt, fartyg, avgång och personal om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var existingStaff = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == TestStaffNumber);
        if (existingStaff is not null)
        {
            _testShipId = existingStaff.WorkplaceId!.Value;
            _ongoingDepartureId = await db.Departures.Where(departure => departure.ShipId == _testShipId).Select(departure => departure.Id).SingleAsync();
            return;
        }

        // Varje rad sparas för sig, eftersom nästa rad behöver id-numret från den förra.
        var route = new Route(TestRouteName);
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testlogg");
        db.Workplaces.Add(ship);
        await db.SaveChangesAsync();

        // En avgång som gick för en timme sedan och kommer fram om sex timmar. Testdatabasen lever bara
        // medan testerna körs, så avgången pågår säkert under hela körningen.
        var departure = new Departure(route.Id, ship.Id, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(6), Departure.NewPublicCode());
        db.Departures.Add(departure);

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        db.Users.Add(new User(TestStaffNumber, "Testlogg", UserRole.Staff, ship.Id, hasher.Hash(ApiFactory.TestPassword)));
        await db.SaveChangesAsync();

        _testShipId = ship.Id;
        _ongoingDepartureId = departure.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // US-1.1, första kriteriet: kategori "Hytt", en plats och en beskrivning sparas som ett problem med
    // status Öppen, fartyget, den pågående avgången, tiden och namnet på den som loggade.
    [Fact]
    public async Task LogIssue_StaffOnOwnShip_Returns201AndSavesOpenIssueWithDepartureTimeAndName()
    {
        // Givet: testkontot är inloggat och arbetar på M/S Testlogg, som är ute på en avgång.
        var client = await _factory.CreateClientForAsync(TestStaffNumber);
        var before = DateTime.UtcNow;

        // När: hen väljer kategori "Hytt", skriver plats och beskrivning och sparar.
        var response = await client.PostAsJsonAsync($"/api/workplaces/{_testShipId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(client, "Hytt"),
            severity = "Medium",
            location = "Testhytt 301",
            description = "Låset går inte att låsa."
        });

        // Så: svaret är 201, med det nya problemets id och adressen till det.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var issueId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        Assert.True(issueId > 0);
        Assert.EndsWith($"/api/issues/{issueId}", response.Headers.Location?.ToString());

        // Så: problemet går att hämta, med status Öppen, fartyget, namnet och en tid som är "nu".
        var issue = await client.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.Equal("Open", issue.GetProperty("status").GetString());
        Assert.Equal("M/S Testlogg", issue.GetProperty("workplaceName").GetString());
        Assert.Equal("Hytt", issue.GetProperty("categoryName").GetString());
        Assert.Equal("Testhytt 301", issue.GetProperty("location").GetString());
        Assert.Equal("Låset går inte att låsa.", issue.GetProperty("description").GetString());
        Assert.Equal("Testlogg", issue.GetProperty("createdByName").GetString());
        Assert.InRange(issue.GetProperty("createdAt").GetDateTime(), before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));

        // Så: historiken har en rad, "Skapad", med samma namn.
        var history = issue.GetProperty("history").EnumerateArray().ToList();
        Assert.Equal("Created", Assert.Single(history).GetProperty("type").GetString());
        Assert.Equal("Testlogg", history[0].GetProperty("userName").GetString());

        // Så: i databasen är problemet kopplat till den pågående avgången.
        Assert.Equal(_ongoingDepartureId, await GetDepartureIdAsync(issueId));
    }

    // Det nya problemet syns direkt i listan över öppna problem på arbetsplatsen (US-1.4).
    [Fact]
    public async Task LogIssue_StaffOnOwnShip_IssueShowsUpInTheOpenList()
    {
        var client = await _factory.CreateClientForAsync(TestStaffNumber);

        var response = await client.PostAsJsonAsync($"/api/workplaces/{_testShipId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(client, "Butik"),
            severity = "Medium",
            location = "Testbutik 302",
            description = "Kassan startar inte."
        });
        var issueId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var list = await client.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_testShipId}/issues");
        Assert.Contains(list.EnumerateArray(), item => item.GetProperty("id").GetInt32() == issueId);
    }

    // US-1.1, andra kriteriet: saknas kategori, plats, beskrivning och svårighetsgrad sparas inget,
    // och svaret säger vilka fält det gäller, på svenska.
    [Fact]
    public async Task LogIssue_EmptyForm_Returns400WithAnErrorPerFieldAndSavesNothing()
    {
        var client = await _factory.CreateClientForAsync(TestStaffNumber);
        var countBefore = await CountIssuesAsync(_testShipId);

        // När: ett tomt formulär skickas. Platsen har bara mellanslag, vilket räknas som tomt.
        var response = await client.PostAsJsonAsync($"/api/workplaces/{_testShipId}/issues", new { location = "   " });

        // Så: 400 i formatet ProblemDetails, med ett fel per fält.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var errors = problem.GetProperty("errors");
        Assert.Equal("Välj en kategori.", errors.GetProperty("categoryId")[0].GetString());
        Assert.Equal("Plats måste anges.", errors.GetProperty("location")[0].GetString());
        Assert.Equal("Beskrivning måste anges.", errors.GetProperty("description")[0].GetString());
        Assert.Equal("Välj svårighetsgrad: Låg, Medel eller Hög.", errors.GetProperty("severity")[0].GetString());

        // Så: inget sparades.
        Assert.Equal(countBefore, await CountIssuesAsync(_testShipId));
    }

    // Saknas bara ett fält nämns bara det fältet.
    [Fact]
    public async Task LogIssue_OnlyDescriptionMissing_Returns400ForThatFieldOnly()
    {
        var client = await _factory.CreateClientForAsync(TestStaffNumber);

        var response = await client.PostAsJsonAsync($"/api/workplaces/{_testShipId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(client, "Hytt"),
            severity = "Medium",
            location = "Testhytt 303"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.Equal("description", Assert.Single(errors.EnumerateObject()).Name);
    }

    // US-1.1, första kriteriet: problemet sparas med den svårighetsgrad som valdes (S3).
    // Alla tre nivåerna skickas som text, som formuläret gör, och läses sedan direkt i databasen.
    [Theory]
    [InlineData("Low", IssueSeverity.Low)]
    [InlineData("Medium", IssueSeverity.Medium)]
    [InlineData("High", IssueSeverity.High)]
    public async Task LogIssue_WithSeverity_SavesTheChosenLevel(string sent, IssueSeverity expected)
    {
        var client = await _factory.CreateClientForAsync(TestStaffNumber);

        var response = await client.PostAsJsonAsync($"/api/workplaces/{_testShipId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(client, "Hytt"),
            severity = sent,
            location = $"Testhytt nivå {sent}",
            description = "Låset går inte att låsa."
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var issueId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        Assert.Equal(expected, await GetSeverityAsync(issueId));

        // Så: svårighetsgraden syns som text i svaren, både på problemets sida och i listan över öppna problem (US-1.4).
        var details = await client.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        Assert.Equal(sent, details.GetProperty("severity").GetString());
        var list = await client.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_testShipId}/issues");
        var row = list.EnumerateArray().Single(item => item.GetProperty("id").GetInt32() == issueId);
        Assert.Equal(sent, row.GetProperty("severity").GetString());
    }

    // US-1.1, andra kriteriet: saknas bara svårighetsgraden sparas inget, och svaret pekar ut just det fältet.
    // Inget är förvalt (S3), så ett anrop utan fältet får aldrig bli till en nivå av sig självt.
    [Fact]
    public async Task LogIssue_OnlySeverityMissing_Returns400ForThatFieldAndSavesNothing()
    {
        var client = await _factory.CreateClientForAsync(TestStaffNumber);
        var countBefore = await CountIssuesAsync(_testShipId);

        var response = await client.PostAsJsonAsync($"/api/workplaces/{_testShipId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(client, "Hytt"),
            location = "Testhytt utan nivå",
            description = "Låset går inte att låsa."
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        var error = Assert.Single(errors.EnumerateObject());
        Assert.Equal("severity", error.Name);
        Assert.Equal("Välj svårighetsgrad: Låg, Medel eller Hög.", error.Value[0].GetString());
        Assert.Equal(countBefore, await CountIssuesAsync(_testShipId));
    }

    // En nivå som inte finns nekas med 400, och inget sparas. Det gäller både påhittad text,
    // ett tal som inte är någon nivå, och värdet null.
    [Theory]
    [InlineData("\"Kritisk\"")]
    [InlineData("\"\"")]
    [InlineData("7")]
    [InlineData("0")]
    [InlineData("null")]
    public async Task LogIssue_SeverityThatIsNoLevel_Returns400AndSavesNothing(string severityAsJson)
    {
        var client = await _factory.CreateClientForAsync(TestStaffNumber);
        var categoryId = await GetCategoryIdAsync(client, "Hytt");
        var countBefore = await CountIssuesAsync(_testShipId);

        // Kroppen skrivs som rå JSON, så att värdet kan vara både text, tal och null.
        var json = $$"""{"categoryId":{{categoryId}},"location":"Testhytt fel nivå","description":"Låset går inte att låsa.","severity":{{severityAsJson}}}""";
        var response = await client.PostAsync($"/api/workplaces/{_testShipId}/issues", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(countBefore, await CountIssuesAsync(_testShipId));
    }

    // Ett kategori-id som inte finns ger 400 med en begriplig text, och inget sparas.
    [Fact]
    public async Task LogIssue_CategoryThatDoesNotExist_Returns400AndSavesNothing()
    {
        var client = await _factory.CreateClientForAsync(TestStaffNumber);
        var countBefore = await CountIssuesAsync(_testShipId);

        var response = await client.PostAsJsonAsync($"/api/workplaces/{_testShipId}/issues", new
        {
            categoryId = 999_999,
            severity = "Medium",
            location = "Testhytt 304",
            description = "Beskrivning."
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("kategori", problem.GetProperty("detail").GetString());
        Assert.Equal(countBefore, await CountIssuesAsync(_testShipId));
    }

    // Den som anropar kan inte bestämma vem som loggade, vilken status problemet får, när det loggades
    // eller vilken arbetsplats det hamnar på. Sådana fält i anropet har ingen verkan.
    [Fact]
    public async Task LogIssue_RequestWithExtraFields_IgnoresThemAndUsesTokenAndServerClock()
    {
        var client = await _factory.CreateClientForAsync(TestStaffNumber);
        var nordvagId = await GetOwnWorkplaceIdAsync("1001");
        var nordvagCountBefore = await CountIssuesAsync(nordvagId);

        var response = await client.PostAsJsonAsync($"/api/workplaces/{_testShipId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(client, "Hytt"),
            severity = "Medium",
            location = "Testhytt 305",
            description = "Försök att förfalska.",
            createdById = 1,
            createdByName = "Anton",
            status = "Resolved",
            createdAt = "2020-01-01T00:00:00Z",
            workplaceId = nordvagId,
            isRecurring = true
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var issueId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var issue = await client.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");

        // Så: namnet är testkontots, statusen är Öppen, tiden är i år och arbetsplatsen är den i adressen.
        Assert.Equal("Testlogg", issue.GetProperty("createdByName").GetString());
        Assert.Equal("Open", issue.GetProperty("status").GetString());
        Assert.True(issue.GetProperty("createdAt").GetDateTime() > DateTime.UtcNow.AddMinutes(-5));
        Assert.Equal("M/S Testlogg", issue.GetProperty("workplaceName").GetString());
        Assert.False(issue.GetProperty("isRecurring").GetBoolean());
        Assert.Equal(nordvagCountBefore, await CountIssuesAsync(nordvagId));
    }

    // MB-3, andra kriteriet: den som arbetar på ett fartyg försöker logga på ett annat. Det nekas med 403
    // och inget sparas. Testet går åt båda hållen: testkontot mot M/S Nordvåg, och Ida mot M/S Testlogg.
    [Theory]
    [InlineData(TestStaffNumber, "1001")]
    [InlineData("1001", TestStaffNumber)]
    public async Task LogIssue_StaffOnAnotherWorkplace_Returns403AndSavesNothing(string attacker, string victim)
    {
        var client = await _factory.CreateClientForAsync(attacker);
        var otherWorkplaceId = await GetOwnWorkplaceIdAsync(victim);
        var countBefore = await CountIssuesAsync(otherWorkplaceId);

        var response = await client.PostAsJsonAsync($"/api/workplaces/{otherWorkplaceId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(client, "Hytt"),
            severity = "Medium",
            location = "Smyghytt",
            description = "Ska inte sparas."
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(countBefore, await CountIssuesAsync(otherWorkplaceId));
    }

    // US-5.2, andra kriteriet: Sara är ruttansvarig för rutten som M/S Nordvåg går på. Hon får läsa
    // fartygets problem men inte logga något där. Skiftledaren på fartyget får det, som jämförelse i andra tester.
    [Fact]
    public async Task LogIssue_RouteManagerOnOwnRoute_Returns403AndSavesNothing()
    {
        var sara = await _factory.CreateClientForAsync("3001");
        var nordvagId = await GetOwnWorkplaceIdAsync("1001");
        var countBefore = await CountIssuesAsync(nordvagId);

        // Givet: Sara får läsa fartygets problem. Det visar att nekandet nedan gäller just att ändra.
        Assert.Equal(HttpStatusCode.OK, (await sara.GetAsync($"/api/workplaces/{nordvagId}/issues")).StatusCode);

        var response = await sara.PostAsJsonAsync($"/api/workplaces/{nordvagId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(sara, "Hytt"),
            severity = "Medium",
            location = "Smyghytt",
            description = "Ska inte sparas."
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(countBefore, await CountIssuesAsync(nordvagId));
    }

    // Behörigheten avgörs före valideringen: Sara med ett tomt formulär får 403, inte en lista över fält som saknas.
    [Fact]
    public async Task LogIssue_RouteManagerWithEmptyForm_Returns403AndNotValidationErrors()
    {
        var sara = await _factory.CreateClientForAsync("3001");
        var nordvagId = await GetOwnWorkplaceIdAsync("1001");

        var response = await sara.PostAsJsonAsync($"/api/workplaces/{nordvagId}/issues", new { });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("errors", await response.Content.ReadAsStringAsync());
    }

    // Behörighetsmatrisen: admin (9001) loggar inga problem.
    [Fact]
    public async Task LogIssue_Admin_Returns403AndSavesNothing()
    {
        var admin = await _factory.CreateClientForAsync("9001");
        var nordvagId = await GetOwnWorkplaceIdAsync("1001");
        var countBefore = await CountIssuesAsync(nordvagId);

        var response = await admin.PostAsJsonAsync($"/api/workplaces/{nordvagId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(admin, "Hytt"),
            severity = "Medium",
            location = "Smyghytt",
            description = "Ska inte sparas."
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(countBefore, await CountIssuesAsync(nordvagId));
    }

    // Utan token går det inte att logga något (401), och inget sparas.
    [Fact]
    public async Task LogIssue_WithoutToken_Returns401AndSavesNothing()
    {
        var anonymous = _factory.CreateClient();
        var countBefore = await CountIssuesAsync(_testShipId);

        var response = await anonymous.PostAsJsonAsync($"/api/workplaces/{_testShipId}/issues", new
        {
            categoryId = 1,
            severity = "Medium",
            location = "Smyghytt",
            description = "Ska inte sparas."
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(countBefore, await CountIssuesAsync(_testShipId));
    }

    // Hjälpmetod: slår upp id för en kategori genom API:t, som formuläret gör.
    private static async Task<int> GetCategoryIdAsync(HttpClient client, string name)
    {
        var categories = await client.GetFromJsonAsync<JsonElement>("/api/categories");
        return categories.EnumerateArray()
            .Single(category => category.GetProperty("name").GetString() == name)
            .GetProperty("id").GetInt32();
    }

    // Hjälpmetod: frågar API:t vilken arbetsplats ett konto hör till.
    private async Task<int> GetOwnWorkplaceIdAsync(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        return me.GetProperty("workplaceId").GetInt32();
    }

    // Hjälpmetod: räknar alla problem på en arbetsplats direkt i databasen, både öppna och stängda.
    private async Task<int> CountIssuesAsync(int workplaceId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Issues.CountAsync(issue => issue.WorkplaceId == workplaceId);
    }

    // Hjälpmetod: läser ett problems svårighetsgrad direkt i databasen.
    private async Task<IssueSeverity> GetSeverityAsync(int issueId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Issues.Where(issue => issue.Id == issueId).Select(issue => issue.Severity).SingleAsync();
    }

    // Hjälpmetod: läser vilken avgång ett problem är kopplat till, direkt i databasen.
    private async Task<int?> GetDepartureIdAsync(int issueId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Issues.Where(issue => issue.Id == issueId).Select(issue => issue.DepartureId).SingleAsync();
    }
}
