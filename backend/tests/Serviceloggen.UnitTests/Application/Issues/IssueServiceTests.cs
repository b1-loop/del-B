using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Issues;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.UnitTests.Application.Issues;

// Enhetstester för IssueService. De körs utan databas: kontraktet IIssueRepository ersätts
// av en låtsasversion (fake) längst ner i filen. Det som testas här är behörighetsregeln,
// alltså vem som får se vilken arbetsplats. Sorteringen testas mot en riktig databas i IssueRepositoryTests.
public class IssueServiceTests
{
    // Påhittade id-nummer för de två arbetsplatserna.
    private const int ShipId = 1;
    private const int TerminalId = 2;

    private readonly FakeIssueRepository _issues = new();
    private readonly IssueService _service;

    // xUnit skapar en ny instans av testklassen för varje test, så varje test börjar med
    // ett problem på fartyget och ett i terminalen.
    public IssueServiceTests()
    {
        _issues.Add(ShipId, new OpenIssueItem(10, "Hytt 7312", "Hytt", "Ida", DateTime.UtcNow, IsRecurring: true));
        _issues.Add(TerminalId, new OpenIssueItem(20, "Incheckning fil 3", "Skyltning", "Omar", DateTime.UtcNow, IsRecurring: false));
        _service = new IssueService(_issues);
    }

    // US-1.4 och US-5.2: personal och skiftledare får listan för sin egen arbetsplats.
    // [Theory] kör samma test en gång per [InlineData]-rad, med radens värden som parametrar.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task GetOpenIssues_OwnWorkplace_ReturnsTheWorkplaceIssues(UserRole role)
    {
        // Givet: en användare som arbetar på fartyget.
        var user = new CurrentUser(Id: 7, role, WorkplaceId: ShipId);

        // När: hen ber om fartygets öppna problem.
        var list = await _service.GetOpenIssuesAsync(user, ShipId);

        // Så: hen får fartygets problem, och bara det.
        var item = Assert.Single(list);
        Assert.Equal("Hytt 7312", item.Location);
    }

    // US-5.2 och MB-3: den som arbetar på fartyget får inte se terminalens problem,
    // även om hen byter id i anropet. Databasen tillfrågas aldrig.
    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    public async Task GetOpenIssues_OtherWorkplace_ThrowsAndNeverAsksTheDatabase(UserRole role)
    {
        // Givet: en användare som arbetar på fartyget.
        var user = new CurrentUser(Id: 7, role, WorkplaceId: ShipId);

        // När och Så: hen ber om terminalens problem och nekas.
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(user, TerminalId));

        // Så: repositoryt anropades aldrig. Kontrollen gjordes före frågan, inte efter.
        Assert.Empty(_issues.RequestedWorkplaceIds);
    }

    // US-1.7, andra kriteriet, åt andra hållet: terminalpersonal får inte se fartygets problem.
    [Fact]
    public async Task GetOpenIssues_TerminalStaffAsksForShip_Throws()
    {
        var omar = new CurrentUser(Id: 8, UserRole.Staff, WorkplaceId: TerminalId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(omar, ShipId));

        Assert.Empty(_issues.RequestedWorkplaceIds);
    }

    // MB-3: en arbetsplats som inte finns ger samma nej som en annans arbetsplats,
    // så att svaret inte avslöjar vilka arbetsplatser som finns.
    [Fact]
    public async Task GetOpenIssues_WorkplaceThatDoesNotExist_ThrowsSameErrorAsOtherWorkplace()
    {
        var user = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: ShipId);

        var unknown = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(user, 999));
        var other = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(user, TerminalId));

        Assert.Equal(other.Message, unknown.Message);
    }

    // Behörighetsmatrisen: admin ser inga problem. Ruttansvarig nekas tills US-5.2 (#23) är byggd.
    // Ingen av rollerna har en arbetsplats.
    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.RouteManager)]
    public async Task GetOpenIssues_RoleWithoutWorkplace_Throws(UserRole role)
    {
        var user = new CurrentUser(Id: 9, role, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(user, ShipId));

        Assert.Empty(_issues.RequestedWorkplaceIds);
    }

    // En personal vars konto saknar arbetsplats (ska inte finnas, men kontot kan vara fel upplagt)
    // får inte se någon arbetsplats alls.
    [Fact]
    public async Task GetOpenIssues_StaffWithoutWorkplace_Throws()
    {
        var user = new CurrentUser(Id: 7, UserRole.Staff, WorkplaceId: null);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetOpenIssuesAsync(user, ShipId));
    }

    // Låtsasversion av IIssueRepository. Den håller problemen i minnet, per arbetsplats,
    // och skriver upp vilka arbetsplatser någon har frågat efter.
    private class FakeIssueRepository : IIssueRepository
    {
        private readonly Dictionary<int, List<OpenIssueItem>> _byWorkplace = new();

        // Varje anrop skrivs upp här, så att ett test kan visa att repositoryt aldrig anropades.
        public List<int> RequestedWorkplaceIds { get; } = new();

        public void Add(int workplaceId, OpenIssueItem item)
        {
            if (!_byWorkplace.ContainsKey(workplaceId))
            {
                _byWorkplace[workplaceId] = new List<OpenIssueItem>();
            }

            _byWorkplace[workplaceId].Add(item);
        }

        public Task<IReadOnlyList<OpenIssueItem>> GetOpenByWorkplaceAsync(int workplaceId)
        {
            RequestedWorkplaceIds.Add(workplaceId);

            IReadOnlyList<OpenIssueItem> result = _byWorkplace.TryGetValue(workplaceId, out var items)
                ? items
                : new List<OpenIssueItem>();

            // Task.FromResult gör ett färdigt svar av ett värde, eftersom här inte finns något att vänta på.
            return Task.FromResult(result);
        }
    }
}
