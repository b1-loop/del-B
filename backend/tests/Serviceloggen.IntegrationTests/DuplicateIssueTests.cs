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

// Testar dubblettvarningen (US-1.3) genom hela kedjan: token, controller, IssueService, databasen och felhanteringen.
// Den som loggar samma kategori och plats som redan är öppet på arbetsplatsen får 409 med det befintliga problemet,
// och ingenting sparas. Med "confirmDuplicate" (knappen "Spara ändå") sparas det.
//
// Klassen har en egen rutt, "Testrutt Dubbel", med två fartyg och tre konton:
// 8201 (personal på "M/S Testdubbel"), 8202 (skiftledare på samma fartyg, för att kunna stänga)
// och 8203 (personal på "M/S Testgranne", för att visa att en annan arbetsplats inte räknas och inte får veta något).
// Varje test använder en egen plats ("Dubbelhytt 1", "Dubbelhytt 2" ...), så att testerna inte påverkar varandra.
[Collection(ApiCollection.Name)]
public class DuplicateIssueTests : IAsyncLifetime
{
    private const string StaffNumber = "8201";
    private const string ShiftLeaderNumber = "8202";
    private const string NeighbourStaffNumber = "8203";

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _shipId;
    private int _neighbourShipId;

    public DuplicateIssueTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets rutt, två fartyg och tre konton om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var existingStaff = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == StaffNumber);
        if (existingStaff is not null)
        {
            _shipId = existingStaff.WorkplaceId!.Value;
            _neighbourShipId = await db.Workplaces.Where(workplace => workplace.Name == "M/S Testgranne").Select(workplace => workplace.Id).SingleAsync();
            return;
        }

        var route = new Route("Testrutt Dubbel");
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testdubbel");
        var neighbour = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testgranne");
        db.Workplaces.AddRange(ship, neighbour);
        await db.SaveChangesAsync();

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var passwordHash = hasher.Hash(ApiFactory.TestPassword);
        db.Users.AddRange(
            new User(StaffNumber, "Testdubbel", UserRole.Staff, ship.Id, passwordHash),
            new User(ShiftLeaderNumber, "Testledare Dubbel", UserRole.ShiftLeader, ship.Id, passwordHash),
            new User(NeighbourStaffNumber, "Testgranne", UserRole.Staff, neighbour.Id, passwordHash));
        await db.SaveChangesAsync();

        _shipId = ship.Id;
        _neighbourShipId = neighbour.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // US-1.3, första kriteriet: samma kategori och plats är redan öppet. Svaret är 409 i formatet ProblemDetails,
    // med det befintliga problemet, och inget nytt problem sparas.
    [Fact]
    public async Task LogIssue_SameCategoryAndLocationAlreadyOpen_Returns409WithTheExistingIssueAndSavesNothing()
    {
        // Givet: skiftledaren har loggat ett problem i Dubbelhytt 1.
        var shiftLeader = await _factory.CreateClientForAsync(ShiftLeaderNumber);
        var existingId = await LogAndGetIdAsync(shiftLeader, _shipId, "Hytt", "Dubbelhytt 1");
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var countBefore = await CountIssuesAsync(_shipId);

        // När: personalen försöker logga samma kategori och plats.
        var response = await LogAsync(staff, _shipId, "Hytt", "Dubbelhytt 1");

        // Så: 409, som ProblemDetails med svensk text.
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(409, problem.GetProperty("status").GetInt32());
        Assert.Equal("Problemet är redan loggat", problem.GetProperty("title").GetString());
        Assert.Equal("Det finns redan ett öppet problem på den här platsen.", problem.GetProperty("detail").GetString());

        // Så: det befintliga problemet står i svaret, med det som appen behöver för att visa det och länka till det.
        var existing = problem.GetProperty("existingIssue");
        Assert.Equal(existingId, existing.GetProperty("id").GetInt32());
        Assert.Equal("Dubbelhytt 1", existing.GetProperty("location").GetString());
        Assert.Equal("Hytt", existing.GetProperty("categoryName").GetString());
        Assert.Equal("Testledare Dubbel", existing.GetProperty("createdByName").GetString());
        Assert.InRange(existing.GetProperty("createdAt").GetDateTime(), DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddSeconds(1));

        // Så: ingenting sparades.
        Assert.Equal(countBefore, await CountIssuesAsync(_shipId));
    }

    // US-1.3, andra kriteriet: platsen räknas som samma med andra versaler och fler mellanslag.
    [Theory]
    [InlineData("dubbelhytt  2")]
    [InlineData("  DUBBELHYTT 2  ")]
    public async Task LogIssue_SameLocationWithOtherCaseAndSpaces_Returns409WithTheExistingIssue(string written)
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var existingId = await EnsureOpenAsync(staff, "Hytt", "Dubbelhytt 2");

        var response = await LogAsync(staff, _shipId, "Hytt", written);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(existingId, problem.GetProperty("existingIssue").GetProperty("id").GetInt32());
    }

    // "Spara ändå": med confirmDuplicate sparas problemet fast samma redan är öppet. Båda står sedan i listan,
    // och det nya är märkt som återkommande, eftersom samma plats har loggats inom 30 dagar (KF-6).
    [Fact]
    public async Task LogIssue_DuplicateConfirmed_Returns201AndBothAreOpen()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var firstId = await LogAndGetIdAsync(staff, _shipId, "Hytt", "Dubbelhytt 3");

        var response = await LogAsync(staff, _shipId, "Hytt", "Dubbelhytt 3", confirmDuplicate: true);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var secondId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var list = (await staff.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_shipId}/issues")).EnumerateArray().ToList();
        Assert.Contains(list, item => item.GetProperty("id").GetInt32() == firstId);
        var second = list.Single(item => item.GetProperty("id").GetInt32() == secondId);
        Assert.True(second.GetProperty("isRecurring").GetBoolean());
    }

    // Finns flera öppna på samma plats pekar varningen på det äldsta. Här testas sorteringen i databasfrågan.
    [Fact]
    public async Task LogIssue_TwoAlreadyOpenAtTheLocation_WarningPointsAtTheOldest()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var oldestId = await LogAndGetIdAsync(staff, _shipId, "Hytt", "Dubbelhytt 4");
        await LogAndGetIdAsync(staff, _shipId, "Hytt", "Dubbelhytt 4", confirmDuplicate: true);

        var response = await LogAsync(staff, _shipId, "Hytt", "Dubbelhytt 4");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(oldestId, problem.GetProperty("existingIssue").GetProperty("id").GetInt32());
    }

    // Varningen gäller bara öppna problem. När det första är stängt går samma plats att logga igen utan varning.
    // Då är det i stället regeln om återkommande problem som gäller.
    [Fact]
    public async Task LogIssue_EarlierIssueIsClosed_Returns201WithoutWarning()
    {
        var shiftLeader = await _factory.CreateClientForAsync(ShiftLeaderNumber);
        var firstId = await LogAndGetIdAsync(shiftLeader, _shipId, "Hytt", "Dubbelhytt 5");
        var closeResponse = await shiftLeader.PostAsJsonAsync($"/api/issues/{firstId}/close", new { status = "Resolved", comment = "Bytte lås.", version = 1 });
        Assert.True(closeResponse.IsSuccessStatusCode, $"Stängningen gav {(int)closeResponse.StatusCode}.");

        var response = await LogAsync(shiftLeader, _shipId, "Hytt", "Dubbelhytt 5");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var secondId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var second = await shiftLeader.GetFromJsonAsync<JsonElement>($"/api/issues/{secondId}");
        Assert.True(second.GetProperty("isRecurring").GetBoolean());
    }

    // Samma plats i en annan kategori, och en annan plats i samma kategori, är inte samma problem.
    [Fact]
    public async Task LogIssue_OtherCategoryOrOtherLocation_Returns201WithoutWarning()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        await LogAndGetIdAsync(staff, _shipId, "Hytt", "Dubbelhytt 6");

        var otherCategory = await LogAsync(staff, _shipId, "Butik", "Dubbelhytt 6");
        var otherLocation = await LogAsync(staff, _shipId, "Hytt", "Dubbelhytt 60");

        Assert.Equal(HttpStatusCode.Created, otherCategory.StatusCode);
        Assert.Equal(HttpStatusCode.Created, otherLocation.StatusCode);
    }

    // Ett problem hör till en arbetsplats (KF-3): samma kategori och plats på grannfartyget ger ingen varning här.
    [Fact]
    public async Task LogIssue_SameLocationIsOpenOnAnotherWorkplace_Returns201WithoutWarning()
    {
        var neighbour = await _factory.CreateClientForAsync(NeighbourStaffNumber);
        await LogAndGetIdAsync(neighbour, _neighbourShipId, "Hytt", "Dubbelhytt 7");
        var staff = await _factory.CreateClientForAsync(StaffNumber);

        var response = await LogAsync(staff, _shipId, "Hytt", "Dubbelhytt 7");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // MB-3: personal på grannfartyget försöker logga på vårt fartyg, på en plats där ett problem är öppet.
    // Svaret är 403 och inte 409, och det innehåller inget om det befintliga problemet. Varningen går alltså
    // inte att använda för att ta reda på vad som är öppet på en annan arbetsplats, inte ens med confirmDuplicate.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LogIssue_StaffFromAnotherWorkplace_Returns403WithoutTheExistingIssue(bool confirmDuplicate)
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        await EnsureOpenAsync(staff, "Hytt", "Dubbelhytt 8");
        var neighbour = await _factory.CreateClientForAsync(NeighbourStaffNumber);
        var countBefore = await CountIssuesAsync(_shipId);

        var response = await LogAsync(neighbour, _shipId, "Hytt", "Dubbelhytt 8", confirmDuplicate);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("existingIssue", body);
        Assert.DoesNotContain("Dubbelhytt", body);
        Assert.Equal(countBefore, await CountIssuesAsync(_shipId));
    }

    // Ett ofullständigt formulär ger valideringsfel (400) och inte en dubblettvarning, även om platsen redan är öppen.
    // Användaren ska rätta formuläret först.
    [Fact]
    public async Task LogIssue_DuplicateLocationButNoDescription_Returns400AndNotTheWarning()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        await EnsureOpenAsync(staff, "Hytt", "Dubbelhytt 9");

        var response = await staff.PostAsJsonAsync($"/api/workplaces/{_shipId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(staff, "Hytt"),
            severity = "Medium",
            location = "Dubbelhytt 9",
            description = ""
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(problem.GetProperty("errors").TryGetProperty("description", out _));
        Assert.False(problem.TryGetProperty("existingIssue", out _));
    }

    // Hjälpmetod: skickar formuläret "Logga problem" och lämnar tillbaka hela svaret.
    private static async Task<HttpResponseMessage> LogAsync(HttpClient client, int workplaceId, string categoryName, string location, bool confirmDuplicate = false)
    {
        return await client.PostAsJsonAsync($"/api/workplaces/{workplaceId}/issues", new
        {
            categoryId = await GetCategoryIdAsync(client, categoryName),
            severity = "Medium",
            location,
            description = "Testbeskrivning.",
            confirmDuplicate
        });
    }

    // Hjälpmetod: loggar ett problem som ska gå igenom, och lämnar tillbaka dess id.
    private static async Task<int> LogAndGetIdAsync(HttpClient client, int workplaceId, string categoryName, string location, bool confirmDuplicate = false)
    {
        var response = await LogAsync(client, workplaceId, categoryName, location, confirmDuplicate);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    // Hjälpmetod för tester som körs flera gånger med olika värden ([Theory]): ser till att platsen har ett öppet
    // problem och lämnar tillbaka id:t på det äldsta. Första gången loggas det, nästa gång finns det redan.
    private async Task<int> EnsureOpenAsync(HttpClient client, string categoryName, string location)
    {
        var response = await LogAsync(client, _shipId, categoryName, location);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        return response.StatusCode == HttpStatusCode.Created
            ? body.GetProperty("id").GetInt32()
            : body.GetProperty("existingIssue").GetProperty("id").GetInt32();
    }

    // Hjälpmetod: slår upp en kategoris id på namnet, genom API:t.
    private static async Task<int> GetCategoryIdAsync(HttpClient client, string name)
    {
        var categories = await client.GetFromJsonAsync<JsonElement>("/api/categories");

        return categories.EnumerateArray()
            .Single(category => category.GetProperty("name").GetString() == name)
            .GetProperty("id").GetInt32();
    }

    // Hjälpmetod: räknar alla problem på en arbetsplats direkt i databasen, öppna som stängda.
    private async Task<int> CountIssuesAsync(int workplaceId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.Issues.CountAsync(issue => issue.WorkplaceId == workplaceId);
    }
}
