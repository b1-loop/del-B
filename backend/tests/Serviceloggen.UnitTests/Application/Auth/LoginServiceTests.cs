using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.UnitTests.Application.Auth;

// Enhetstester för LoginService. De körs utan databas, utan riktig hashning och utan JWT:
// de tre kontrakten ersätts av enkla låtsasversioner (fakes) längst ner i filen.
// Det går eftersom LoginService bara känner till gränssnitten.
public class LoginServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc);

    private readonly FakeUserRepository _users = new();
    private readonly FakePasswordHasher _passwordHasher = new();
    private readonly LoginService _service;

    // xUnit skapar en ny instans av testklassen för varje test, så varje test börjar med samma läge:
    // en skiftledare med anställningsnummer 1002 och lösenordet "ratt-losenord".
    public LoginServiceTests()
    {
        _users.Add(new User("1002", "Anton", UserRole.ShiftLeader, workplaceId: 7, _passwordHasher.Hash("ratt-losenord")));
        _service = new LoginService(_users, _passwordHasher, new FakeTokenService());
    }

    [Fact]
    public async Task Login_ValidCredentials_ReturnsTokenRoleAndWorkplace()
    {
        // US-5.1, första kriteriet: ett giltigt konto ger det som behövs för rätt startvy.
        var result = await _service.LoginAsync("1002", "ratt-losenord", Now);

        Assert.NotNull(result);
        Assert.Equal("token-for-1002", result.AccessToken);
        Assert.Equal(Now.AddHours(12), result.ExpiresAt);
        Assert.Equal("Anton", result.Name);
        Assert.Equal("ShiftLeader", result.Role);
        Assert.Equal(7, result.WorkplaceId);
    }

    [Fact]
    public async Task Login_WrongPassword_ReturnsNull()
    {
        // US-5.1, andra kriteriet: fel lösenord ger ingen inloggning.
        var result = await _service.LoginAsync("1002", "fel-losenord", Now);

        Assert.Null(result);
    }

    [Fact]
    public async Task Login_UnknownEmployeeNumber_ReturnsNullJustLikeWrongPassword()
    {
        // US-5.1 och MB-6: ett nummer som inte finns ger exakt samma svar som fel lösenord,
        // så att det inte går att ta reda på vilka nummer som finns.
        var result = await _service.LoginAsync("0000", "ratt-losenord", Now);

        Assert.Null(result);
    }

    [Fact]
    public async Task Login_UnknownEmployeeNumber_StillDoesPasswordWork()
    {
        // MB-6: även svarstiden ska vara lik. Testet kontrollerar att det tunga arbetet görs en gång
        // också när numret saknas. HashCalls räknas från noll här, efter uppställningen i konstruktorn.
        _passwordHasher.HashCalls = 0;

        await _service.LoginAsync("0000", "vad-som-helst", Now);

        Assert.Equal(1, _passwordHasher.HashCalls);
    }

    [Theory]
    [InlineData(null, "ratt-losenord")]
    [InlineData("", "ratt-losenord")]
    [InlineData("   ", "ratt-losenord")]
    [InlineData("1002", null)]
    [InlineData("1002", "")]
    public async Task Login_MissingField_ReturnsNullWithoutAskingTheDatabase(string? employeeNumber, string? password)
    {
        var result = await _service.LoginAsync(employeeNumber, password, Now);

        Assert.Null(result);
        Assert.Equal(0, _users.Lookups);
    }

    [Fact]
    public async Task Login_EmployeeNumberWithSpaces_IsTrimmed()
    {
        // Ett mellanslag efter numret, t.ex. från mobilens tangentbord, ska inte stoppa inloggningen.
        var result = await _service.LoginAsync(" 1002 ", "ratt-losenord", Now);

        Assert.NotNull(result);
    }

    [Fact]
    public async Task Login_FiveWrongPasswords_LocksOutEvenTheRightPassword()
    {
        // MB-6: givet fem misslyckade inloggningar på samma konto inom 15 minuter.
        await FailLoginAsync("1002", times: 5, from: Now);

        // När: jag försöker igen, nu med rätt lösenord. Så: kontot är låst och jag släpps inte in.
        var result = await _service.LoginAsync("1002", "ratt-losenord", Now.AddMinutes(5));

        Assert.Null(result);
    }

    [Fact]
    public async Task Login_FourWrongPasswordsThenRight_Succeeds()
    {
        // Fyra fel är under gränsen. Den som till slut skriver rätt ska komma in.
        await FailLoginAsync("1002", times: 4, from: Now);

        var result = await _service.LoginAsync("1002", "ratt-losenord", Now.AddMinutes(4));

        Assert.NotNull(result);
    }

    [Fact]
    public async Task Login_LockedAccountAfter15Minutes_SucceedsAgain()
    {
        // Låsningen är tillfällig. Den började vid det femte felet, fyra minuter efter det första.
        await FailLoginAsync("1002", times: 5, from: Now);
        var lockedAt = Now.AddMinutes(4);

        var result = await _service.LoginAsync("1002", "ratt-losenord", lockedAt.AddMinutes(15));

        Assert.NotNull(result);
    }

    [Fact]
    public async Task Login_WrongPassword_SavesTheFailedAttempt()
    {
        // Räkningen måste sparas. Annars börjar varje försök om från noll och kontot låses aldrig.
        await _service.LoginAsync("1002", "fel-losenord", Now);

        Assert.Equal(1, _users.Saves);
    }

    [Fact]
    public async Task Login_LockedAccount_StillDoesPasswordWork()
    {
        // MB-6: svarstiden ska inte avslöja att kontot finns och är låst.
        await FailLoginAsync("1002", times: 5, from: Now);
        _passwordHasher.HashCalls = 0;

        await _service.LoginAsync("1002", "ratt-losenord", Now.AddMinutes(5));

        Assert.Equal(1, _passwordHasher.HashCalls);
    }

    // Hjälpmetod: gör ett antal inloggningsförsök med fel lösenord, med en minuts mellanrum.
    private async Task FailLoginAsync(string employeeNumber, int times, DateTime from)
    {
        for (var i = 0; i < times; i++)
        {
            await _service.LoginAsync(employeeNumber, "fel-losenord", from.AddMinutes(i));
        }
    }

    // --- Låtsasversioner (fakes) av kontrakten ---

    // En användarlista i minnet i stället för en databas. Räknar också hur många gånger någon har frågat.
    private class FakeUserRepository : IUserRepository
    {
        private readonly List<User> _users = new();

        public int Lookups { get; private set; }

        public void Add(User user) => _users.Add(user);

        // Task.FromResult paketerar ett färdigt svar som en Task, eftersom kontraktet är asynkront.
        public Task<User?> GetByEmployeeNumberAsync(string employeeNumber)
        {
            Lookups++;
            return Task.FromResult(_users.SingleOrDefault(user => user.EmployeeNumber == employeeNumber));
        }

        // Räknar hur många gånger någon har bett om att spara.
        public int Saves { get; private set; }

        // Användarna ligger redan i minnet, så det finns inget att spara. Faken räknar bara anropen.
        public Task SaveChangesAsync()
        {
            Saves++;
            return Task.CompletedTask;
        }
    }

    // "Hashar" genom att sätta en text framför lösenordet. Det är inte säkert, men det behövs inte här:
    // testerna ska pröva LoginService, inte hashningen. Den riktiga har egna tester.
    private class FakePasswordHasher : IPasswordHasher
    {
        public int HashCalls { get; set; }

        public string Hash(string password)
        {
            HashCalls++;
            return "hash:" + password;
        }

        public bool Verify(string passwordHash, string password) => passwordHash == "hash:" + password;
    }

    // Lämnar en token som går att känna igen i testet, och en giltighetstid på tolv timmar.
    private class FakeTokenService : ITokenService
    {
        public AccessToken CreateToken(User user, DateTime utcNow)
        {
            return new AccessToken("token-for-" + user.EmployeeNumber, utcNow.AddHours(12));
        }
    }
}
