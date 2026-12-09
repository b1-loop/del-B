using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Workplaces;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.UnitTests.Application.Workplaces;

// Enhetstester för WorkplaceService. De körs utan databas, med en låtsasversion (fake)
// av IWorkplaceRepository längst ner i filen. Det som testas är vem som får ett svar
// och vilken arbetsplats som efterfrågas. Själva databasfrågan testas i integrationstesterna.
public class WorkplaceServiceTests
{
    private const int ShipId = 1;
    private static readonly DateTime Now = new(2026, 12, 9, 19, 0, 0, DateTimeKind.Utc);

    private readonly FakeWorkplaceRepository _workplaces = new();
    private readonly WorkplaceService _service;

    public WorkplaceServiceTests()
    {
        _workplaces.Add(new WorkplaceOverview(ShipId, "M/S Nordvåg", WorkplaceType.Ship, "Göteborg–Kiel", OngoingDeparture: null));
        _service = new WorkplaceService(_workplaces);
    }

    // US-5.1, första kriteriet: personal och skiftledare får sin egen arbetsplats, den som står i token.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task GetMyWorkplace_UserWithWorkplace_ReturnsThatWorkplace(UserRole role)
    {
        var user = new CurrentUser(Id: 7, role, WorkplaceId: ShipId);

        var overview = await _service.GetMyWorkplaceAsync(user, Now);

        // Så: svaret gäller fartyget, och repositoryt fick just användarens arbetsplats och den inskickade tiden.
        Assert.Equal("M/S Nordvåg", overview.Name);
        Assert.Equal((ShipId, Now), Assert.Single(_workplaces.Requests));
    }

    // Behörighetsmatrisen: ruttansvarig och admin har ingen arbetsplats och nekas. Databasen tillfrågas aldrig.
    [Theory]
    [InlineData(UserRole.RouteManager)]
    [InlineData(UserRole.Admin)]
    public async Task GetMyWorkplace_RoleWithoutWorkplace_Throws(UserRole role)
    {
        var user = new CurrentUser(Id: 9, role, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetMyWorkplaceAsync(user, Now));

        Assert.Empty(_workplaces.Requests);
    }

    // Rollen avgör, inte bara om det råkar stå en arbetsplats i token:
    // en admin nekas även om kontot skulle vara fel upplagt med en arbetsplats.
    [Fact]
    public async Task GetMyWorkplace_AdminWithWorkplaceInToken_StillThrows()
    {
        var user = new CurrentUser(Id: 9, UserRole.Admin, WorkplaceId: ShipId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetMyWorkplaceAsync(user, Now));

        Assert.Empty(_workplaces.Requests);
    }

    // En arbetsplats som inte finns i databasen är ett fel i datan, inte ett nej till användaren.
    // Då kastas ett vanligt fel, som felhanteringen gör om till 500.
    [Fact]
    public async Task GetMyWorkplace_WorkplaceMissingInDatabase_ThrowsUnexpectedError()
    {
        var user = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: 404);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.GetMyWorkplaceAsync(user, Now));
    }

    // Låtsasversion av IWorkplaceRepository. Den håller översikterna i minnet
    // och skriver upp varje fråga, med arbetsplats och tid.
    private class FakeWorkplaceRepository : IWorkplaceRepository
    {
        private readonly Dictionary<int, WorkplaceOverview> _overviews = new();

        public List<(int WorkplaceId, DateTime UtcNow)> Requests { get; } = new();

        public void Add(WorkplaceOverview overview)
        {
            _overviews[overview.Id] = overview;
        }

        public Task<WorkplaceOverview?> GetOverviewAsync(int workplaceId, DateTime utcNow)
        {
            Requests.Add((workplaceId, utcNow));

            // GetValueOrDefault lämnar null om arbetsplatsen inte finns i samlingen.
            return Task.FromResult(_overviews.GetValueOrDefault(workplaceId));
        }

        // WorkplaceService.GetMyWorkplaceAsync använder inte den här metoden. Anropas den ändå är det ett fel i testet.
        public Task<bool> IsOnRouteManagedByAsync(int workplaceId, int userId)
        {
            throw new NotSupportedException("Används inte av GetMyWorkplaceAsync.");
        }
    }
}
