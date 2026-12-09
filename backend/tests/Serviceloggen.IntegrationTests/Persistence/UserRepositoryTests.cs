using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.IntegrationTests.Persistence;

// Testar UserRepository mot en riktig databas med seed-datan.
// Det är ett integrationstest, eftersom det som testas är just mötet mellan vår kod och PostgreSQL.
[Collection(ApiCollection.Name)]
public class UserRepositoryTests
{
    private readonly ApiFactory _factory;

    public UserRepositoryTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetByEmployeeNumber_ExistingUser_ReturnsUserWithRoleAndWorkplace()
    {
        // Testet ber om kontraktet, inte om klassen. Att det fungerar visar också
        // att kopplingen i DependencyInjection är rätt.
        await using var scope = _factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();

        // När: vi hämtar skiftledaren Anton från seed-datan.
        var user = await users.GetByEmployeeNumberAsync("1002");

        // Så: vi får rätt person, med det som inloggningen behöver: roll och arbetsplats.
        Assert.NotNull(user);
        Assert.Equal("Anton", user.Name);
        Assert.Equal(UserRole.ShiftLeader, user.Role);
        Assert.NotNull(user.WorkplaceId);
    }

    [Fact]
    public async Task GetByEmployeeNumber_UnknownNumber_ReturnsNull()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();

        // När: numret inte finns. Så: svaret är null, inget fel kastas.
        // Inloggningen ska kunna svara likadant oavsett om numret eller lösenordet var fel (US-5.1, MB-6).
        var user = await users.GetByEmployeeNumberAsync("0000");

        Assert.Null(user);
    }
}
