using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// Samlar beviset för MB-2: någon försöker radera ett problem för att dölja att det har hänt (KF-4).
// 1. DELETE /api/issues/{id} nekas för alla roller, eftersom det inte finns någon sådan endpoint, och problemet finns kvar.
// 2. Historiken på ett stängt problem går inte att ändra. Den går bara att lägga till i, och bara medan problemet är öppet.
// 3. Sedan US-1.8 finns PUT /api/issues/{id}, som rättar ett öppet problem. Den skriver inte om historiken:
//    en rättning lägger till en rad med det som stod förut, och de rader som fanns är orörda.
//
// Klassen har en egen rutt, "Testrutt Arkiv", med fartyget "M/S Testarkiv" och två konton:
// 7901 (personal) och 7902 (skiftledare). Varje test loggar ett eget problem där.
[Collection(ApiCollection.Name)]
public class NothingIsDeletedTests : IAsyncLifetime
{
    private const string TestStaffNumber = "7901";
    private const string TestShiftLeaderNumber = "7902";

    private readonly ApiFactory _factory;
    private int _shipId;

    public NothingIsDeletedTests(ApiFactory factory)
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
            _shipId = existingStaff.WorkplaceId!.Value;
            return;
        }

        var route = new Route("Testrutt Arkiv");
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testarkiv");
        db.Workplaces.Add(ship);
        await db.SaveChangesAsync();

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var passwordHash = hasher.Hash(ApiFactory.TestPassword);
        db.Users.AddRange(
            new User(TestStaffNumber, "Testpersonal Arkiv", UserRole.Staff, ship.Id, passwordHash),
            new User(TestShiftLeaderNumber, "Testledare Arkiv", UserRole.ShiftLeader, ship.Id, passwordHash));
        await db.SaveChangesAsync();

        _shipId = ship.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // MB-2, första punkten: vilken roll som helst skickar DELETE /api/issues/{id}. Anropet nekas med 405
    // (metoden finns inte), och problemet finns kvar med sin historik.
    // Rollerna är personal och skiftledare på problemets arbetsplats, ruttansvarig och admin.
    [Theory]
    [InlineData(TestStaffNumber)]
    [InlineData(TestShiftLeaderNumber)]
    [InlineData("3001")]
    [InlineData("9001")]
    public async Task DeleteIssue_AnyRole_Returns405AndIssueRemains(string employeeNumber)
    {
        var issueId = await LogIssueAsync("Arkivhytt 901");
        var before = await ReadIssueJsonAsync(issueId);
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.DeleteAsync($"/api/issues/{issueId}");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(before, await ReadIssueJsonAsync(issueId));
    }

    // Utan inloggning går det inte heller, och problemet finns kvar.
    [Fact]
    public async Task DeleteIssue_WithoutToken_IsRejectedAndIssueRemains()
    {
        var issueId = await LogIssueAsync("Arkivhytt 902");
        var before = await ReadIssueJsonAsync(issueId);

        var response = await _factory.CreateClient().DeleteAsync($"/api/issues/{issueId}");

        // Svaret är 405 eller 401 beroende på vilken kontroll som hinner först. Det viktiga är att det är ett nej.
        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.MethodNotAllowed, HttpStatusCode.Unauthorized });
        Assert.Equal(before, await ReadIssueJsonAsync(issueId));
    }

    // Det finns ingen väg in för att ändra eller ta bort ett problem eller dess historik.
    // Skiftledaren, som har mest behörighet på arbetsplatsen, provar varje metod som brukar ändra eller radera,
    // på problemet självt och på adresserna för kommentarer och stängning, plus några påhittade adresser för historiken.
    // Svaret är 405 (adressen finns, men inte med den metoden) eller 404 (adressen finns inte). Problemet är oförändrat.
    // PUT på problemet självt står inte med här: den finns sedan US-1.8 och har två egna tester nedanför.
    [Theory]
    [InlineData("PATCH", "")]
    [InlineData("PUT", "/comments")]
    [InlineData("PATCH", "/comments")]
    [InlineData("DELETE", "/comments")]
    [InlineData("DELETE", "/comments/1")]
    [InlineData("PUT", "/comments/1")]
    [InlineData("PUT", "/close")]
    [InlineData("DELETE", "/close")]
    [InlineData("DELETE", "/history")]
    [InlineData("PUT", "/history")]
    [InlineData("DELETE", "/events/1")]
    [InlineData("POST", "/reopen")]
    public async Task ChangeOrDelete_AnyOtherWay_IsRejectedAndIssueIsUnchanged(string method, string suffix)
    {
        var issueId = await LogIssueAsync("Arkivhytt 903");
        var shiftLeader = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        await shiftLeader.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Tekniker kallad." });
        var before = await ReadIssueJsonAsync(issueId);

        // Anropet har ett innehåll som ser ut som ett försök att skriva om historiken.
        var request = new HttpRequestMessage(new HttpMethod(method), $"/api/issues/{issueId}{suffix}")
        {
            Content = JsonContent.Create(new { comment = "Inget har hänt.", status = "Open", history = Array.Empty<object>() })
        };
        var response = await shiftLeader.SendAsync(request);

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.MethodNotAllowed, HttpStatusCode.NotFound });
        Assert.Equal(before, await ReadIssueJsonAsync(issueId));
    }

    // PUT finns för att rätta ett problem (US-1.8), men den tar bara emot kategori, plats, svårighetsgrad och beskrivning.
    // Ett anrop som i stället försöker skriva om historiken och statusen saknar de fälten och nekas med 400.
    // Problemet är oförändrat.
    [Fact]
    public async Task Put_TryingToRewriteHistoryAndStatus_Returns400AndIssueIsUnchanged()
    {
        var issueId = await LogIssueAsync("Arkivhytt 905");
        var shiftLeader = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        await shiftLeader.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Tekniker kallad." });
        var before = await ReadIssueJsonAsync(issueId);

        var response = await shiftLeader.PutAsJsonAsync($"/api/issues/{issueId}", new { comment = "Inget har hänt.", status = "Resolved", history = Array.Empty<object>(), version = 2 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, await ReadIssueJsonAsync(issueId));
    }

    // En rättning som går igenom skriver inte om något i historiken (MB-2, MB-7). Också med extra fält i anropet
    // som försöker byta status och tömma historiken är de rader som fanns exakt som förut,
    // statusen är densamma, och det enda som har hänt med historiken är att en rad har lagts till sist.
    [Fact]
    public async Task Put_ValidCorrection_OnlyAddsToHistoryAndNeverChangesEarlierRowsOrStatus()
    {
        var issueId = await LogIssueAsync("Arkivhytt 906");
        var shiftLeader = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        await shiftLeader.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Tekniker kallad." });
        var before = JsonDocument.Parse(await ReadIssueJsonAsync(issueId)).RootElement;
        var historyBefore = before.GetProperty("history").EnumerateArray().Select(item => item.GetRawText()).ToList();

        var response = await shiftLeader.PutAsJsonAsync($"/api/issues/{issueId}", new
        {
            categoryId = before.GetProperty("categoryId").GetInt32(),
            location = "Arkivhytt 960",
            description = before.GetProperty("description").GetString(),
            severity = before.GetProperty("severity").GetString(),
            version = before.GetProperty("version").GetInt32(),
            // Fält som inte hör till en rättning. API:t ska inte bry sig om dem.
            status = "Resolved",
            history = Array.Empty<object>(),
            createdByName = "Någon annan"
        });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var after = JsonDocument.Parse(await ReadIssueJsonAsync(issueId)).RootElement;
        var historyAfter = after.GetProperty("history").EnumerateArray().Select(item => item.GetRawText()).ToList();

        // Så: de två rader som fanns är tecken för tecken desamma, och en rad har lagts till.
        Assert.Equal(historyBefore.Count + 1, historyAfter.Count);
        Assert.Equal(historyBefore, historyAfter.Take(historyBefore.Count));
        Assert.Equal("Arkivhytt 906", after.GetProperty("history").EnumerateArray().Last().GetProperty("previousLocation").GetString());

        // Och: det som inte hör till en rättning är orört.
        Assert.Equal("Open", after.GetProperty("status").GetString());
        Assert.Equal(before.GetProperty("createdByName").GetString(), after.GetProperty("createdByName").GetString());
        Assert.Equal(before.GetProperty("createdAt").GetString(), after.GetProperty("createdAt").GetString());
    }

    // MB-2, andra punkten: historiken på ett stängt problem går inte att ändra.
    // De enda två anrop som lägger till något i historiken är att kommentera och att stänga, och ett stängt
    // problem säger nej till båda. Efteråt är problemet och historiken exakt som när det stängdes.
    [Fact]
    public async Task ClosedIssue_CommentOrCloseAgain_IsRejectedAndHistoryIsUnchanged()
    {
        // Givet: ett problem med en kommentar, stängt av skiftledaren som Åtgärdad.
        var issueId = await LogIssueAsync("Arkivhytt 904");
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var shiftLeader = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        await staff.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Tekniker kallad." });
        var closed = await shiftLeader.PostAsJsonAsync($"/api/issues/{issueId}/close", new { status = "Resolved", comment = "Bytte låscylinder.", version = 2 });
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);
        var before = await ReadIssueJsonAsync(issueId);
        var currentVersion = JsonDocument.Parse(before).RootElement.GetProperty("version").GetInt32();

        // När: någon försöker lägga till en kommentar i efterhand.
        var comment = await staff.PostAsJsonAsync($"/api/issues/{issueId}/comments", new { comment = "Det var aldrig något fel." });

        // När: skiftledaren försöker stänga igen med en annan status, först med rätt version och sedan med en gammal.
        var closeAgain = await shiftLeader.PostAsJsonAsync($"/api/issues/{issueId}/close", new { status = "CannotBeResolvedOnBoard", comment = "Ändrar mig.", version = currentVersion });
        var closeWithOldVersion = await shiftLeader.PostAsJsonAsync($"/api/issues/{issueId}/close", new { status = "CannotBeResolvedOnBoard", comment = "Ändrar mig.", version = 2 });

        // Så: alla tre nekas.
        Assert.Equal(HttpStatusCode.BadRequest, comment.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, closeAgain.StatusCode);
        Assert.Equal("Problemet är redan stängt.", (await closeAgain.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.Conflict, closeWithOldVersion.StatusCode);

        // Så: problemet är exakt som när det stängdes: status, version och alla tre raderna i historiken.
        var after = await ReadIssueJsonAsync(issueId);
        Assert.Equal(before, after);
        var history = JsonDocument.Parse(after).RootElement.GetProperty("history").EnumerateArray().ToList();
        Assert.Equal(new[] { "Created", "Comment", "Closed" }, history.Select(row => row.GetProperty("type").GetString()));
        Assert.Equal("Bytte låscylinder.", history[2].GetProperty("comment").GetString());
    }

    // Ett stängt problem finns kvar och går att läsa (arkiverat, inte borttaget), fast det inte längre är med i listan över öppna.
    [Fact]
    public async Task ClosedIssue_IsNoLongerInTheOpenListButCanStillBeRead()
    {
        var issueId = await LogIssueAsync("Arkivhytt 905");
        var shiftLeader = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        await shiftLeader.PostAsJsonAsync($"/api/issues/{issueId}/close", new { status = "Resolved", comment = "Bytte låscylinder.", version = 1 });

        var openList = await shiftLeader.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_shipId}/issues");
        var read = await shiftLeader.GetAsync($"/api/issues/{issueId}");

        Assert.DoesNotContain(issueId, openList.EnumerateArray().Select(item => item.GetProperty("id").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    // Databasens eget skydd: även kod som går förbi API:t och försöker ta bort ett problem får nej,
    // eftersom historiken pekar på problemet och kopplingen är satt till Restrict (IssueConfiguration).
    // 23503 är Postgres felkod för "en annan rad pekar på den här" (foreign key violation).
    [Fact]
    public async Task Database_DeletingAnIssue_IsRefusedBecauseItsHistoryPointsToIt()
    {
        var issueId = await LogIssueAsync("Arkivhytt 906");

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM "Issues" WHERE "Id" = {issueId}"""));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, exception.SqlState);
        Assert.True(await db.Issues.AnyAsync(issue => issue.Id == issueId));
    }

    // Hjälpmetod: loggar ett problem på testfartyget som testets personal och lämnar tillbaka dess id.
    private async Task<int> LogIssueAsync(string location)
    {
        var staff = await _factory.CreateClientForAsync(TestStaffNumber);
        var categories = await staff.GetFromJsonAsync<JsonElement>("/api/categories");
        var categoryId = categories.EnumerateArray().First().GetProperty("id").GetInt32();

        var response = await staff.PostAsJsonAsync($"/api/workplaces/{_shipId}/issues", new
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

    // Hjälpmetod: hämtar hela problemet som JSON-text, läst av skiftledaren på arbetsplatsen.
    // Två sådana texter jämförs före och efter ett anrop. Är de lika har ingenting ändrats:
    // varken status, version, beskrivning eller någon rad i historiken.
    private async Task<string> ReadIssueJsonAsync(int issueId)
    {
        var shiftLeader = await _factory.CreateClientForAsync(TestShiftLeaderNumber);
        return await shiftLeader.GetStringAsync($"/api/issues/{issueId}");
    }
}
