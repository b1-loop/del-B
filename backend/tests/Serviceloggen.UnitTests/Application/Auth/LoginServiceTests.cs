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
