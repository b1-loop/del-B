using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// Testar att avgångarna i en riktig databas har sin publika kod till passagerarsidan (US-4.2, MB-4),
// och att databasen själv håller fast att två avgångar aldrig får samma kod.
[Collection(ApiCollection.Name)]
public class DeparturePublicCodeTests
{
    private readonly ApiFactory _factory;

    public DeparturePublicCodeTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Varje avgång i testdatan har en kod med rätt längd och bara tillåtna tecken, och ingen kod finns två gånger.
    [Fact]
    public async Task SeededDepartures_AllHaveAValidAndUniquePublicCode()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var codes = await db.Departures.Select(departure => departure.PublicCode).ToListAsync();

        Assert.NotEmpty(codes);
        Assert.All(codes, code =>
        {
            Assert.Equal(Departure.PublicCodeLength, code.Length);
            Assert.All(code, character => Assert.Contains(character, Departure.PublicCodeAlphabet));
        });
        Assert.Equal(codes.Count, codes.Distinct().Count());
    }

    // Det unika indexet: en andra avgång med en kod som redan finns går inte att spara.
    [Fact]
    public async Task SavingADepartureWithACodeThatExists_IsRefusedByTheDatabase()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var existing = await db.Departures.OrderBy(departure => departure.Id).FirstAsync();

        db.Departures.Add(new Departure(existing.RouteId, existing.ShipId,
            DateTime.UtcNow.AddDays(400), DateTime.UtcNow.AddDays(401), existing.PublicCode));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
