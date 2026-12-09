using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// Testar låsningen vid upprepade felaktiga inloggningar (MB-6) genom hela kedjan:
// HTTP, LoginService, regeln i User och databasen, där räkningen måste finnas kvar mellan anropen.
// Varje test skapar ett eget konto. Databasen delas med andra testklasser,
// och ett låst seed-konto hade fått deras inloggningar att misslyckas.
[Collection(ApiCollection.Name)]
public class LoginLockoutTests
{
    private readonly ApiFactory _factory;
    private readonly HttpClient _client;

    public LoginLockoutTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Login_SixthAttemptAfterFiveFailures_IsRefusedEvenWithRightPassword()
    {
        // Givet: fem misslyckade inloggningar på samma konto inom 15 minuter.
        await CreateUserAsync("7001");
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var failed = await LoginAsync("7001", "fel-losenord");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        // När: jag försöker igen, med rätt lösenord.
        var response = await LoginAsync("7001", ApiFactory.TestPassword);

        // Så: kontot är låst och jag släpps inte in (MB-6, första kriteriet).
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_LockedAccount_AnswersExactlyLikeUnknownEmployeeNumber()
    {
        // Givet: ett låst konto och ett anställningsnummer som inte finns.
        await CreateUserAsync("7002");
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            await LoginAsync("7002", "fel-losenord");
        }

        var locked = await LoginAsync("7002", ApiFactory.TestPassword);
        var unknown = await LoginAsync("0000", ApiFactory.TestPassword);

        // Så: svaren går inte att skilja åt. Felet avslöjar varken att kontot finns
        // eller att det är låst (MB-6, andra kriteriet).
        // Innehållet i ett svar är en ström som bara kan läsas en gång, så texterna sparas i variabler.
        var lockedTitle = await ReadTitleAsync(locked);
        var unknownTitle = await ReadTitleAsync(unknown);
        Assert.Equal(unknown.StatusCode, locked.StatusCode);
        Assert.Equal(unknownTitle, lockedTitle);
        Assert.Equal("Fel anställningsnummer eller lösenord", lockedTitle);
    }

    [Fact]
    public async Task Login_FifthFailure_SavesLockForFifteenMinutes()
    {
        await CreateUserAsync("7003");
        var before = DateTime.UtcNow;

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            await LoginAsync("7003", "fel-losenord");
        }

        // Så: låsningen står i databasen och slutar ungefär 15 minuter fram.
        // Testet tillåter en minuts marginal, eftersom det inte styr API:ts klocka.
        var user = await ReadUserAsync("7003");
        Assert.NotNull(user.LockedUntil);
        Assert.InRange(user.LockedUntil.Value, before.AddMinutes(14), before.AddMinutes(16));
    }

    [Fact]
    public async Task Login_FourFailuresThenRightPassword_SucceedsAndResetsCounter()
    {
        // Givet: fyra fel, alltså ett under gränsen.
        await CreateUserAsync("7004");
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            await LoginAsync("7004", "fel-losenord");
        }

        // Räkningen har sparats mellan anropen. Varje anrop är ett eget HTTP-anrop med en egen AppDbContext.
        Assert.Equal(4, (await ReadUserAsync("7004")).FailedLoginCount);

        // När: rätt lösenord. Så: inloggningen lyckas och räknaren är nollställd.
        var response = await LoginAsync("7004", ApiFactory.TestPassword);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await ReadUserAsync("7004")).FailedLoginCount);
    }

    [Fact]
    public async Task Login_AfterLockHasExpired_SucceedsAgain()
    {
        // Givet: ett låst konto.
        await CreateUserAsync("7005");
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            await LoginAsync("7005", "fel-losenord");
        }

        // När: låsningen har gått ut. Testet kan inte vänta 15 minuter, så det flyttar i stället
        // sluttiden till det förflutna direkt i databasen. Värdena skickas som parametrar, inte som text i SQL.
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var expired = DateTime.UtcNow.AddMinutes(-1);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""UPDATE "Users" SET "LockedUntil" = {expired} WHERE "EmployeeNumber" = {"7005"}""");
        }

        var response = await LoginAsync("7005", ApiFactory.TestPassword);

        // Så: kontot är öppet igen utan att någon har låst upp det. Låsningen är tillfällig.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // Skapar ett eget testkonto (personal på första arbetsplatsen) med testlösenordet.
    private async Task CreateUserAsync(string employeeNumber)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var workplaceId = await db.Workplaces.Select(workplace => workplace.Id).FirstAsync();

        db.Users.Add(new User(employeeNumber, "Testkonto", UserRole.Staff, workplaceId,
            passwordHasher.Hash(ApiFactory.TestPassword)));
        await db.SaveChangesAsync();
    }

    // Läser användaren direkt ur databasen, i ett nytt scope, så att vi ser det som verkligen är sparat.
    private async Task<User> ReadUserAsync(string employeeNumber)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.Users.SingleAsync(user => user.EmployeeNumber == employeeNumber);
    }

    private Task<HttpResponseMessage> LoginAsync(string employeeNumber, string password)
    {
        return _client.PostAsJsonAsync("/api/auth/login", new { employeeNumber, password });
    }

    private static async Task<string?> ReadTitleAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();

        return body.GetProperty("title").GetString();
    }
}
