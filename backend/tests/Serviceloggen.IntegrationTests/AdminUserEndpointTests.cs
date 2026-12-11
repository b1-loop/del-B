using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// Testar /api/admin/users och /api/admin/workplaces genom hela kedjan (#85).
//
// Klassen har en egen rutt, "Testrutt Konton", med fartyget "M/S Testkonton" och terminalen "Terminal Testkonton".
// Admin är seed-datans konto 9001. Varje test lägger in användare med egna anställningsnummer (77xx),
// så att testerna inte krockar med varandra.
[Collection(ApiCollection.Name)]
public class AdminUserEndpointTests : IAsyncLifetime
{
    private const string AdminNumber = "9001";

    private readonly ApiFactory _factory;

    // Sätts i InitializeAsync.
    private int _shipId;
    private int _terminalId;

    public AdminUserEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar klassens egen rutt, fartyg och terminal om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (!await db.Workplaces.AnyAsync(workplace => workplace.Name == "M/S Testkonton"))
        {
            var route = new Domain.Entities.Route("Testrutt Konton");
            db.Routes.Add(route);
            await db.SaveChangesAsync();

            db.Workplaces.AddRange(
                new Workplace(route.Id, WorkplaceType.Ship, "M/S Testkonton"),
                new Workplace(route.Id, WorkplaceType.Terminal, "Terminal Testkonton"));
            await db.SaveChangesAsync();
        }

        _shipId = await db.Workplaces.Where(workplace => workplace.Name == "M/S Testkonton").Select(workplace => workplace.Id).SingleAsync();
        _terminalId = await db.Workplaces.Where(workplace => workplace.Name == "Terminal Testkonton").Select(workplace => workplace.Id).SingleAsync();
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    private object NewUser(string number, string role = "Staff", string name = "Test Testsson") =>
        new { employeeNumber = number, name, role, workplaceId = _shipId };

    private async Task<User?> FindUserAsync(string number)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.EmployeeNumber == number);
    }

    private async Task<int> CountUsersAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.Users.CountAsync();
    }

    // Loggar in genom API:t, precis som appen gör.
    private Task<HttpResponseMessage> LoginAsync(string number, string password) =>
        _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { employeeNumber = number, password });

    // ---- Första kriteriet: admin lägger in en användare, som kan logga in med det slumpade lösenordet ----

    [Fact]
    public async Task Create_Admin_Returns201WithAPasswordThatTheNewUserCanLogInWith()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var response = await admin.PostAsJsonAsync("/api/admin/users", NewUser("7701"));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var password = body.GetProperty("password").GetString()!;

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("7701", body.GetProperty("user").GetProperty("employeeNumber").GetString());
        Assert.Equal("Staff", body.GetProperty("user").GetProperty("role").GetString());
        Assert.Equal("M/S Testkonton", body.GetProperty("user").GetProperty("workplaceName").GetString());
        Assert.Matches("^[a-z2-9]{4}(-[a-z2-9]{4}){3}$", password);

        // Den nya användaren loggar in och ser sin egen arbetsplats, men inte en annan.
        var login = await LoginAsync("7701", password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/workplaces/{_shipId}/issues")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/workplaces/{_terminalId}/issues")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/users")).StatusCode);

        // Ett annat lösenord går inte.
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync("7701", password + "x")).StatusCode);
    }

    // I databasen finns bara hashen. Lösenordet står inte i någon kolumn.
    [Fact]
    public async Task Create_StoresOnlyAHashOfThePassword()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);
        var body = await (await admin.PostAsJsonAsync("/api/admin/users", NewUser("7702"))).Content.ReadFromJsonAsync<JsonElement>();
        var password = body.GetProperty("password").GetString()!;

        var saved = await FindUserAsync("7702");

        Assert.NotNull(saved);
        Assert.NotEqual(password, saved.PasswordHash);
        Assert.DoesNotContain(password, saved.PasswordHash);
        Assert.DoesNotContain(password, JsonSerializer.Serialize(new { saved.EmployeeNumber, saved.Name, saved.Role }));
    }

    // Svaret med lösenordet får inte sparas av webbläsare eller mellanled.
    [Fact]
    public async Task Create_TheResponseWithThePassword_IsMarkedNoStore()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var response = await admin.PostAsJsonAsync("/api/admin/users", NewUser("7703"));

        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    // En skiftledare på en terminal går också att lägga in.
    [Fact]
    public async Task Create_ShiftLeaderOnATerminal_IsSavedWithThatRoleAndWorkplace()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var response = await admin.PostAsJsonAsync("/api/admin/users", new { employeeNumber = "7704", name = "Terminal Ledare", role = "ShiftLeader", workplaceId = _terminalId });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = await FindUserAsync("7704");
        Assert.Equal(UserRole.ShiftLeader, saved!.Role);
        Assert.Equal(_terminalId, saved.WorkplaceId);
    }

    // Admin kan inte välja lösenordet själv. Extra fält i anropet struntar API:t i.
    [Fact]
    public async Task Create_APasswordSentByTheCaller_IsIgnored()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var response = await admin.PostAsJsonAsync("/api/admin/users", new { employeeNumber = "7705", name = "Eget Lösenord", role = "Staff", workplaceId = _shipId, password = "Mitt-Eget-123", passwordHash = "Mitt-Eget-123", id = 1 });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotEqual("Mitt-Eget-123", body.GetProperty("password").GetString());
        Assert.NotEqual(1, body.GetProperty("user").GetProperty("id").GetInt32());
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync("7705", "Mitt-Eget-123")).StatusCode);
    }

    // ---- Andra kriteriet: anställningsnumret finns redan ----

    [Fact]
    public async Task Create_EmployeeNumberAlreadyExists_Returns409AndLeavesTheFirstUserUntouched()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);
        var first = await (await admin.PostAsJsonAsync("/api/admin/users", NewUser("7706", name: "Första"))).Content.ReadFromJsonAsync<JsonElement>();
        var before = await CountUsersAsync();

        var second = await admin.PostAsJsonAsync("/api/admin/users", NewUser("7706", role: "ShiftLeader", name: "Andra"));
        var problem = await second.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("Det finns redan en användare med det anställningsnumret.", problem.GetProperty("detail").GetString());
        Assert.False(problem.TryGetProperty("password", out _));
        Assert.Equal(before, await CountUsersAsync());

        // Det första kontot är orört: samma namn, samma roll, och det första lösenordet gäller fortfarande.
        var saved = await FindUserAsync("7706");
        Assert.Equal("Första", saved!.Name);
        Assert.Equal(UserRole.Staff, saved.Role);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync("7706", first.GetProperty("password").GetString()!)).StatusCode);
    }

    // Seed-datans konton går inte att skriva över, inte heller admins eget.
    [Theory]
    [InlineData("1001")]
    [InlineData("9001")]
    public async Task Create_WithTheNumberOfASeededAccount_Returns409AndTheOldPasswordStillWorks(string number)
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var response = await admin.PostAsJsonAsync("/api/admin/users", NewUser(number));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(number, ApiFactory.TestPassword)).StatusCode);
    }

    // Två anrop med samma nummer i samma ögonblick: exakt ett går igenom. Det är databasens unika index som avgör.
    [Fact]
    public async Task Create_TwoRequestsWithTheSameNumberAtOnce_ExactlyOneSucceeds()
    {
        var first = await _factory.CreateClientForAsync(AdminNumber);
        var second = await _factory.CreateClientForAsync(AdminNumber);

        var responses = await Task.WhenAll(
            first.PostAsJsonAsync("/api/admin/users", NewUser("7707")),
            second.PostAsJsonAsync("/api/admin/users", NewUser("7707")));

        var codes = responses.Select(response => response.StatusCode).OrderBy(code => code).ToList();
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], codes);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Users.CountAsync(user => user.EmployeeNumber == "7707"));
    }

    // ---- Det som inte går att lägga in ----

    // Varje fel ger 400 med en svensk förklaring, och ingen användare skapas.
    [Fact]
    public async Task Create_InvalidUser_Returns400WithTheReasonAndSavesNothing()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);
        var before = await CountUsersAsync();

        var cases = new (object Body, string Expected)[]
        {
            (new { name = "Utan Nummer", role = "Staff", workplaceId = _shipId }, "Ange ett anställningsnummer."),
            (new { employeeNumber = "77", name = "Kort Nummer", role = "Staff", workplaceId = _shipId }, "Anställningsnumret ska vara 4 till 20 siffror."),
            (new { employeeNumber = "77a8", name = "Bokstav", role = "Staff", workplaceId = _shipId }, "Anställningsnumret ska vara 4 till 20 siffror."),
            (new { employeeNumber = "7708' OR '1'='1", name = "Injektion", role = "Staff", workplaceId = _shipId }, "Anställningsnumret ska vara 4 till 20 siffror."),
            (new { employeeNumber = "7708", role = "Staff", workplaceId = _shipId }, "Ange ett namn."),
            (new { employeeNumber = "7708", name = new string('a', 101), role = "Staff", workplaceId = _shipId }, "Namnet får vara högst 100 tecken."),
            (new { employeeNumber = "7708", name = "Utan Roll", workplaceId = _shipId }, "Välj en roll."),
            (new { employeeNumber = "7708", name = "Blir Admin", role = "Admin" }, "Admin kan bara lägga in personal och skiftledare."),
            (new { employeeNumber = "7708", name = "Blir Ruttansvarig", role = "RouteManager" }, "Admin kan bara lägga in personal och skiftledare."),
            (new { employeeNumber = "7708", name = "Utan Arbetsplats", role = "Staff" }, "Välj en arbetsplats."),
            (new { employeeNumber = "7708", name = "Okänd Arbetsplats", role = "Staff", workplaceId = 999999 }, "Välj en arbetsplats.")
        };

        foreach (var (body, expected) in cases)
        {
            var response = await admin.PostAsJsonAsync("/api/admin/users", body);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(expected, problem.GetProperty("detail").GetString());
        }

        Assert.Equal(before, await CountUsersAsync());
        Assert.Null(await FindUserAsync("7708"));
    }

    // En roll som inte finns får svaret från säkerhetsgenomgången, utan interna detaljer.
    [Fact]
    public async Task Create_UnknownRole_Returns400WithoutInternalDetails()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var response = await admin.PostAsJsonAsync("/api/admin/users", NewUser("7709", role: "Kapten"));
        var raw = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Anropet gick inte att läsa", raw);
        Assert.DoesNotContain("System.", raw);
        Assert.Null(await FindUserAsync("7709"));
    }

    // Ett namn med HTML sparas som den text det är. Det är appen som skriver ut det som text och inte som kod.
    [Fact]
    public async Task Create_NameWithHtml_IsStoredAsPlainText()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var response = await admin.PostAsJsonAsync("/api/admin/users", NewUser("7710", name: "<script>alert(1)</script>"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("<script>alert(1)</script>", (await FindUserAsync("7710"))!.Name);
    }

    // ---- Tredje kriteriet: listan, utan lösenord ----

    [Fact]
    public async Task GetUsers_Admin_ListsTheUsersWithoutPasswordsOrHashes()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);
        var created = await (await admin.PostAsJsonAsync("/api/admin/users", NewUser("7711"))).Content.ReadFromJsonAsync<JsonElement>();
        var hash = (await FindUserAsync("7711"))!.PasswordHash;

        var raw = await admin.GetStringAsync("/api/admin/users");
        var list = JsonSerializer.Deserialize<JsonElement>(raw).EnumerateArray().ToList();

        var mine = list.Single(item => item.GetProperty("employeeNumber").GetString() == "7711");
        Assert.Equal("M/S Testkonton", mine.GetProperty("workplaceName").GetString());

        // Admin och ruttansvarig finns med, utan arbetsplats.
        var adminRow = list.Single(item => item.GetProperty("employeeNumber").GetString() == AdminNumber);
        Assert.Equal(JsonValueKind.Null, adminRow.GetProperty("workplaceName").ValueKind);

        // Varje rad har exakt de fem fälten, och varken lösenordet eller hashen står någonstans i svaret.
        Assert.All(list, item => Assert.Equal(["id", "employeeNumber", "name", "role", "workplaceName"], item.EnumerateObject().Select(property => property.Name)));
        Assert.DoesNotContain("password", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(created.GetProperty("password").GetString()!, raw);
        Assert.DoesNotContain(hash, raw);

        var numbers = list.Select(item => item.GetProperty("employeeNumber").GetString()).ToList();
        Assert.Equal(numbers.OrderBy(number => number, StringComparer.Ordinal), numbers);
    }

    // Arbetsplatslistan har både fartyg och terminaler.
    [Fact]
    public async Task GetWorkplaces_Admin_ListsShipsAndTerminals()
    {
        var admin = await _factory.CreateClientForAsync(AdminNumber);

        var list = (await admin.GetFromJsonAsync<JsonElement>("/api/admin/workplaces")).EnumerateArray().ToList();

        Assert.Equal("Ship", list.Single(item => item.GetProperty("id").GetInt32() == _shipId).GetProperty("type").GetString());
        Assert.Equal("Terminal", list.Single(item => item.GetProperty("id").GetInt32() == _terminalId).GetProperty("type").GetString());
    }

    // ---- Fjärde kriteriet: andra roller får 403 ----

    // Personal, skiftledare och ruttansvarig nekas på alla tre endpoints, och ingen användare skapas.
    [Theory]
    [InlineData("1001")]
    [InlineData("1002")]
    [InlineData("3001")]
    public async Task UserEndpoints_AnyRoleButAdmin_Return403AndSaveNothing(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);
        var before = await CountUsersAsync();

        var users = await client.GetAsync("/api/admin/users");
        var workplaces = await client.GetAsync("/api/admin/workplaces");
        var create = await client.PostAsJsonAsync("/api/admin/users", NewUser("7712"));
        var raw = await create.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, users.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, workplaces.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Contains("Bara admin får lägga in användare.", raw);
        Assert.DoesNotContain("password", raw, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, await CountUsersAsync());
        Assert.Null(await FindUserAsync("7712"));
    }

    // Den som inte är admin får 403 även för ett nummer som finns, och får alltså inte veta vilka nummer som är upptagna.
    [Fact]
    public async Task Create_NotAdminWithATakenNumber_Gets403Not409()
    {
        var staff = await _factory.CreateClientForAsync("1001");

        var response = await staff.PostAsJsonAsync("/api/admin/users", NewUser("9001"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Utan token kommer inget av anropen fram.
    [Fact]
    public async Task UserEndpoints_WithoutToken_Return401()
    {
        var anonymous = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/workplaces")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/admin/users", NewUser("7713"))).StatusCode);
        Assert.Null(await FindUserAsync("7713"));
    }
}
