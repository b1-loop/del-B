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

// Testar POST /api/issues/{id}/comments genom hela kedjan: token, controller, IssueService, regeln i Issue,
// databasen och felhanteringen. Testerna bevisar US-1.5 (kommentera ett problem) och det som återstod av MB-3
// (kommentera på en annan arbetsplats nekas och inget sparas).
//
// Klassen har en egen rutt, "Testrutt Kommentar", med fartyget "M/S Testkommentar" och två konton:
// 7601 (personal) och 7602 (skiftledare). Varje test loggar ett eget problem där och kommenterar det.
// De som ska nekas är seed-datans konton: Omar (2001, terminalen), Sara (3001, ruttansvarig) och admin (9001).
[Collection(ApiCollection.Name)]
public class AddCommentEndpointTests : IAsyncLifetime
{
    private const string TestRouteName = "Testrutt Kommentar";
    private const string TestStaffNumber = "7601";
    private const string TestShiftLeaderNumber = "7602";

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _shipId;
    private int _staffId;

    public AddCommentEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets rutt, fartyg och två konton om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var existingStaff = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == TestStaffNumber);
        if (existingStaff is not null)
        {
            _staffId = existingStaff.Id;
            _shipId = existingStaff.WorkplaceId!.Value;
            return;
        }

        var route = new Route(TestRouteName);
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testkommentar");
        db.Workplaces.Add(ship);
        await db.SaveChangesAsync();

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var staff = new User(TestStaffNumber, "Testpersonal", UserRole.Staff, ship.Id, hasher.Hash(ApiFactory.TestPassword));
        db.Users.AddRange(
            staff,
            new User(TestShiftLeaderNumber, "Testledare", UserRole.ShiftLeader, ship.Id, hasher.Hash(ApiFactory.TestPassword)));
        await db.SaveChangesAsync();

        _shipId = ship.Id;
        _staffId = staff.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // US-1.5, första kriteriet: kommentaren syns i historiken med namnet på den som skrev och tiden.
    // Problemet är fortfarande öppet efteråt.
    [Fact]
    public async Task AddComment_StaffOnOwnWorkplace_Returns204AndCommentIsInHistoryWithNameAndTime()
    {
        // Givet: ett öppet problem på testkontots arbetsplats.
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var issueId = await LogIssueAsync(staff, "Kommentarhytt 601");
        var before = DateTime.UtcNow;

        // När: hen skriver en kommentar och sparar. Mellanslagen i kanterna ska inte följa med.
        var response = await staff.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "  Tekniker kallad.  " });

        // Så: svaret är 204, och kommentaren är den andra raden i historiken, efter "Skapad".
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var issue = await staff.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        var history = issue.GetProperty("history").EnumerateArray().ToList();
        Assert.Equal(2, history.Count);
        Assert.Equal("Created", history[0].GetProperty("type").GetString());
        Assert.Equal("Comment", history[1].GetProperty("type").GetString());
        Assert.Equal("Tekniker kallad.", history[1].GetProperty("comment").GetString());
        Assert.Equal("Testpersonal", history[1].GetProperty("userName").GetString());
        Assert.InRange(history[1].GetProperty("at").GetDateTime(), before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));

        // Så: en kommentar byter inte status.
        Assert.Equal(JsonValueKind.Null, history[1].GetProperty("toStatus").ValueKind);
        Assert.Equal("Open", issue.GetProperty("status").GetString());
    }

    // Skiftledaren får också kommentera, och flera kommentarer hamnar i den ordning de skrevs.
    // Alla på arbetsplatsen ser vad som har gjorts hittills, även det någon annan skrev.
    [Fact]
    public async Task AddComment_StaffThenShiftLeader_BothAreInHistoryInOrder()
    {
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var shiftLeader = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        var issueId = await LogIssueAsync(staff, "Kommentarhytt 602");

        await staff.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Tekniker kallad." });
        var response = await shiftLeader.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Tekniker kommer i Frederikshavn." });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var history = await GetHistoryAsync(staff, issueId);
        Assert.Equal(new[] { "Testpersonal", "Testpersonal", "Testledare" }, history.Select(row => row.GetProperty("userName").GetString()));
        Assert.Equal("Tekniker kommer i Frederikshavn.", history[2].GetProperty("comment").GetString());
    }

    // US-1.5, andra kriteriet: en tom kommentar sparas inte. Det gäller också bara mellanslag och ett anrop utan text.
    [Theory]
    [InlineData("""{ "comment": "" }""")]
    [InlineData("""{ "comment": "   " }""")]
    [InlineData("""{ "comment": null }""")]
    [InlineData("""{ }""")]
    public async Task AddComment_EmptyComment_Returns400AndSavesNothing(string json)
    {
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var issueId = await LogIssueAsync(staff, "Kommentarhytt 603");

        var response = await staff.PostAsync($"/api/issues/{issueId}/comments", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        // Så: 400 med en text som säger vad som saknas, och historiken har bara raden "Skapad".
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Kommentar måste anges.", problem.GetProperty("detail").GetString());
        Assert.Single(await GetHistoryAsync(staff, issueId));
    }

    // En kommentar som är längre än 1000 tecken nekas, så att ingen kan fylla databasen genom API:t.
    [Fact]
    public async Task AddComment_TooLongComment_Returns400AndSavesNothing()
    {
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var issueId = await LogIssueAsync(staff, "Kommentarhytt 604");

        var response = await staff.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = new string('x', Issue.MaxCommentLength + 1) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Single(await GetHistoryAsync(staff, issueId));
    }

    // MB-3: Omar i terminalen försöker kommentera ett problem på fartyget genom att byta id i anropet.
    // Det nekas med 403 och inget sparas.
    [Fact]
    public async Task AddComment_StaffOnAnotherWorkplace_Returns403AndSavesNothing()
    {
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var issueId = await LogIssueAsync(staff, "Kommentarhytt 605");
        var omar = await _factory.CreateClientForAsync("2001");

        var response = await omar.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Ska inte sparas." });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Single(await GetHistoryAsync(staff, issueId));
    }

    // Behörighetsmatrisen: ruttansvarig får läsa problemen på sin rutt men inte kommentera dem, och admin inte heller.
    // Testet använder ett problem på M/S Nordvåg, som Sara får läsa. Inget sparas, så seed-datan påverkas inte.
    [Theory]
    [InlineData("3001")]
    [InlineData("9001")]
    public async Task AddComment_RouteManagerOrAdmin_Returns403AndSavesNothing(string employeeNumber)
    {
        // Givet: ett öppet problem på M/S Nordvåg, hämtat ur Idas lista.
        var ida = await _factory.CreateClientForAsync("1001");
        var workplace = await ida.GetFromJsonAsync<JsonElement>("/api/me/workplace");
        var openIssues = await ida.GetFromJsonAsync<JsonElement>($"/api/workplaces/{workplace.GetProperty("id").GetInt32()}/issues");
        var issueId = openIssues.EnumerateArray().First().GetProperty("id").GetInt32();
        var historyBefore = (await GetHistoryAsync(ida, issueId)).Count;

        var client = await _factory.CreateClientForAsync(employeeNumber);
        var response = await client.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Ska inte sparas." });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(historyBefore, (await GetHistoryAsync(ida, issueId)).Count);
    }

    // Ett problem som inte finns ger samma 403, med samma text, som ett problem på en annan arbetsplats (beslut 35).
    [Fact]
    public async Task AddComment_IssueDoesNotExist_ReturnsSame403AsForAnotherWorkplace()
    {
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var issueId = await LogIssueAsync(staff, "Kommentarhytt 606");
        var omar = await _factory.CreateClientForAsync("2001");

        var missing = await omar.PostAsJsonAsync("/api/issues/999999/comments", new { comment = "Finns du?" });
        var notMine = await omar.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Finns du?" });

        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, notMine.StatusCode);
        var missingDetail = (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        var notMineDetail = (await notMine.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        Assert.Equal(notMineDetail, missingDetail);
    }

    // Behörigheten avgörs före texten: den som inte får kommentera får 403 även med en tom kommentar (beslut 38).
    [Fact]
    public async Task AddComment_EmptyCommentOnAnotherWorkplace_Returns403Not400()
    {
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var issueId = await LogIssueAsync(staff, "Kommentarhytt 607");
        var omar = await _factory.CreateClientForAsync("2001");

        var response = await omar.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Utan token går det inte att kommentera (401), och inget sparas.
    [Fact]
    public async Task AddComment_WithoutToken_Returns401AndSavesNothing()
    {
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var issueId = await LogIssueAsync(staff, "Kommentarhytt 608");

        var response = await _factory.CreateClient().PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Ska inte sparas." });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Single(await GetHistoryAsync(staff, issueId));
    }

    // Namn och tid kommer från token och servern. Fält i anropet som försöker bestämma dem har ingen verkan:
    // kommentaren sparas i testkontots namn, med tiden nu.
    [Fact]
    public async Task AddComment_RequestTriesToSetUserAndTime_UsesTokenAndServerClock()
    {
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var issueId = await LogIssueAsync(staff, "Kommentarhytt 609");
        var before = DateTime.UtcNow;

        var response = await staff.PostAsJsonAsync($"/api/issues/{issueId}/comments", new
        {
            comment = "Tekniker kallad.",
            userId = 1,
            userName = "Någon Annan",
            at = "2020-01-01T00:00:00Z",
            toStatus = "Resolved"
        });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var issue = await staff.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        var comment = issue.GetProperty("history").EnumerateArray().Last();

        // Sista raden ska vara just kommentaren. Utan den här kontrollen hade testet kunnat titta på raden "Skapad",
        // som har samma namn och nästan samma tid, och varit grönt fast ingen kommentar sparades.
        Assert.Equal("Comment", comment.GetProperty("type").GetString());
        Assert.Equal("Tekniker kallad.", comment.GetProperty("comment").GetString());
        Assert.Equal("Testpersonal", comment.GetProperty("userName").GetString());
        Assert.InRange(comment.GetProperty("at").GetDateTime(), before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));

        // Problemet är fortfarande öppet. En kommentar kan inte användas för att stänga (MB-1).
        Assert.Equal("Open", issue.GetProperty("status").GetString());
    }

    // Ett stängt problem är arkiverat och kan inte kommenteras. Historiken är som den var när det stängdes (MB-2).
    // Det stängda problemet läggs in direkt i databasen, eftersom API:t inte kan stänga problem än (US-1.6).
    [Fact]
    public async Task AddComment_ClosedIssue_Returns400AndHistoryIsUnchanged()
    {
        var issueId = await AddClosedIssueAsync("Kommentarhytt 610");
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);

        var response = await staff.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Ett tillägg i efterhand." });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Problemet är stängt och kan inte kommenteras.", problem.GetProperty("detail").GetString());

        // Historiken har fortfarande två rader: "Skapad" och "Stängd".
        var history = await GetHistoryAsync(staff, issueId);
        Assert.Equal(new[] { "Created", "Closed" }, history.Select(row => row.GetProperty("type").GetString()));
    }

    // Hjälpmetod: loggar ett problem på testfartyget genom API:t och lämnar tillbaka dess id.
    private async Task<int> LogIssueAsync(HttpClient client, string location)
    {
        var categories = await client.GetFromJsonAsync<JsonElement>("/api/categories");
        var categoryId = categories.EnumerateArray().First().GetProperty("id").GetInt32();

        var response = await client.PostAsJsonAsync($"/api/workplaces/{_shipId}/issues", new
        {
            categoryId,
            severity = "Medium",
            location,
            description = "Testbeskrivning.",
            // Flera tester loggar samma plats, och det här testet handlar inte om dubblettvarningen (US-1.3).
            // Därför svarar hjälpmetoden "Spara ändå" i förväg. Varningen testas i DuplicateIssueTests.
            confirmDuplicate = true
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    // Hjälpmetod: hämtar historiken för ett problem genom API:t.
    private static async Task<List<JsonElement>> GetHistoryAsync(HttpClient client, int issueId)
    {
        var issue = await client.GetFromJsonAsync<JsonElement>($"/api/issues/{issueId}");
        return issue.GetProperty("history").EnumerateArray().ToList();
    }

    // Hjälpmetod: lägger in ett stängt problem på testfartyget direkt i databasen.
    private async Task<int> AddClosedIssueAsync(string location)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var categoryId = await db.Categories.Select(category => category.Id).FirstAsync();

        var loggedAt = DateTime.UtcNow.AddHours(-2);
        var issue = new Issue(_shipId, departureId: null, categoryId, _staffId, location, "Testbeskrivning.", severity: IssueSeverity.Medium, loggedAt);
        issue.Close(_staffId, IssueStatus.Resolved, "Lagades.", loggedAt.AddHours(1));

        db.Issues.Add(issue);
        await db.SaveChangesAsync();
        return issue.Id;
    }
}
