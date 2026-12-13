using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests.Persistence;

// Testar WorkplaceRepository mot en riktig databas med seed-datan.
// "Pågående avgång" beror på klockan. Testerna läser därför inte datorns klocka utan väljer själva
// en tidpunkt utifrån en avgång i databasen. Då ger de samma svar oavsett när de körs.
[Collection(ApiCollection.Name)]
public class WorkplaceRepositoryTests
{
    private readonly ApiFactory _factory;

    public WorkplaceRepositoryTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Rubriken i startvyn: fartygets namn, typ och rutt, och avgången som pågår (beslut 13).
    [Fact]
    public async Task GetOverview_ShipDuringDeparture_ReturnsNameRouteAndThatDeparture()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var workplaces = scope.ServiceProvider.GetRequiredService<IWorkplaceRepository>();
        var departure = await GetAnyDepartureAsync(scope);

        // När: översikten hämtas en timme efter att avgången har gått.
        var overview = await workplaces.GetOverviewAsync(departure.ShipId, departure.DepartsAt.AddHours(1));

        // Så: fartyget, rutten och just den avgången kommer tillbaka, med tiderna i UTC.
        Assert.NotNull(overview);
        Assert.Equal("M/S Nordvåg", overview.Name);
        Assert.Equal(WorkplaceType.Ship, overview.Type);
        Assert.Equal("Göteborg–Frederikshavn", overview.RouteName);
        Assert.NotNull(overview.OngoingDeparture);
        Assert.Equal(departure.Id, overview.OngoingDeparture.Id);
        Assert.Equal(departure.DepartsAt, overview.OngoingDeparture.DepartsAt);
        Assert.Equal(DateTimeKind.Utc, overview.OngoingDeparture.DepartsAt.Kind);
    }

    // Gränserna: avgången pågår från och med avgångstiden, men inte längre när fartyget har kommit fram.
    [Fact]
    public async Task GetOverview_ShipAtDepartureAndArrivalTime_FollowsTheBoundaries()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var workplaces = scope.ServiceProvider.GetRequiredService<IWorkplaceRepository>();
        var departure = await GetAnyDepartureAsync(scope);

        // När: tiden är exakt avgångstiden. Så: avgången pågår.
        var atDeparture = await workplaces.GetOverviewAsync(departure.ShipId, departure.DepartsAt);
        Assert.Equal(departure.Id, atDeparture!.OngoingDeparture?.Id);

        // När: tiden är exakt ankomsttiden. Så: fartyget ligger i hamn och ingen avgång pågår,
        // men arbetsplatsen kommer fortfarande tillbaka.
        var atArrival = await workplaces.GetOverviewAsync(departure.ShipId, departure.ArrivesAt);
        Assert.NotNull(atArrival);
        Assert.Null(atArrival.OngoingDeparture);
    }

    // US-1.7: terminalen har aldrig någon avgång, inte ens när ett fartyg är ute.
    [Fact]
    public async Task GetOverview_Terminal_NeverHasADeparture()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var workplaces = scope.ServiceProvider.GetRequiredService<IWorkplaceRepository>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var terminalId = await db.Workplaces
            .Where(workplace => workplace.Name == "Terminal Göteborg")
            .Select(workplace => workplace.Id)
            .SingleAsync();
        var departure = await GetAnyDepartureAsync(scope);

        // När: översikten för terminalen hämtas mitt under en avgång.
        var overview = await workplaces.GetOverviewAsync(terminalId, departure.DepartsAt.AddHours(1));

        Assert.NotNull(overview);
        Assert.Equal("Terminal Göteborg", overview.Name);
        Assert.Equal(WorkplaceType.Terminal, overview.Type);
        Assert.Null(overview.OngoingDeparture);
    }

    // En arbetsplats som inte finns ger null, inget fel.
    [Fact]
    public async Task GetOverview_UnknownWorkplace_ReturnsNull()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var workplaces = scope.ServiceProvider.GetRequiredService<IWorkplaceRepository>();

        var overview = await workplaces.GetOverviewAsync(workplaceId: 999_999, DateTime.UtcNow);

        Assert.Null(overview);
    }

    // Hjälpmetod: hämtar en av de seedade avgångarna, den första i tiden.
    private static async Task<Departure> GetAnyDepartureAsync(AsyncServiceScope scope)
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Departures.OrderBy(departure => departure.DepartsAt).FirstAsync();
    }
}
