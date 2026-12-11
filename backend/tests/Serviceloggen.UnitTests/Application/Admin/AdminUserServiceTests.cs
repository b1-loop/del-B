using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Admin;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.UnitTests.Application.Admin;

// Enhetstester för AdminUserService (#85). De kör utan databas, med ett låtsasrepository och en låtsashashare längst ner.
// Uppställningen: arbetsplats 1 är fartyget "M/S Test", arbetsplats 2 är "Terminal Test",
// och anställningsnumret 5001 är redan upptaget.
public class AdminUserServiceTests
{
    private const int ShipId = 1;
    private const int TerminalId = 2;
    private const string TakenNumber = "5001";

    private static readonly CurrentUser Admin = new(1, UserRole.Admin, WorkplaceId: null);

    private readonly FakeAdminUserRepository _repository = new();
    private readonly AdminUserService _service;

    public AdminUserServiceTests()
    {
        _service = new AdminUserService(_repository, new FakePasswordHasher());
        _repository.Users.Add(new User(TakenNumber, "Redan Inlagd", UserRole.Staff, ShipId, "hash:gammalt"));
    }

    private static CreateUserRequest Request(string? number = "5002", string? name = "Ny Person", UserRole? role = UserRole.Staff, int? workplaceId = ShipId) =>
        new(number, name, role, workplaceId);

    // ---- Första kriteriet: admin lägger in en användare och får ett slumpat lösenord ----

    [Theory]
    [InlineData(UserRole.Staff, ShipId, "M/S Test")]
    [InlineData(UserRole.ShiftLeader, TerminalId, "Terminal Test")]
    public async Task Create_AdminWithValidUser_SavesTheUserAndReturnsThePassword(UserRole role, int workplaceId, string workplaceName)
    {
        var created = await _service.CreateAsync(Admin, Request(role: role, workplaceId: workplaceId));

        var saved = _repository.Users.Last();
        Assert.Equal("5002", saved.EmployeeNumber);
        Assert.Equal("Ny Person", saved.Name);
        Assert.Equal(role, saved.Role);
        Assert.Equal(workplaceId, saved.WorkplaceId);

        Assert.Equal("5002", created.User.EmployeeNumber);
        Assert.Equal(workplaceName, created.User.WorkplaceName);
        Assert.Matches("^[a-z2-9]{4}(-[a-z2-9]{4}){3}$", created.Password);
    }

    // Det som sparas är hashen av just det lösenord som admin fick, aldrig lösenordet självt.
    [Fact]
    public async Task Create_StoresTheHashOfTheReturnedPassword_NotThePassword()
    {
        var created = await _service.CreateAsync(Admin, Request());

        var saved = _repository.Users.Last();
        Assert.Equal("hash:" + created.Password, saved.PasswordHash);
        Assert.NotEqual(created.Password, saved.PasswordHash);
    }

    // Två användare får aldrig samma lösenord.
    [Fact]
    public async Task Create_TwoUsers_GetDifferentPasswords()
    {
        var first = await _service.CreateAsync(Admin, Request(number: "5002"));
        var second = await _service.CreateAsync(Admin, Request(number: "5003"));

        Assert.NotEqual(first.Password, second.Password);
    }

    // Mellanslag runt numret och namnet tas bort innan något sparas.
    [Fact]
    public async Task Create_TrimsEmployeeNumberAndName()
    {
        await _service.CreateAsync(Admin, Request(number: " 5002 ", name: "  Ny Person  "));

        var saved = _repository.Users.Last();
        Assert.Equal("5002", saved.EmployeeNumber);
        Assert.Equal("Ny Person", saved.Name);
    }

    // ---- Det som inte går att lägga in ----

    [Theory]
    [InlineData(null, AdminUserService.EmployeeNumberRequired)]
    [InlineData("", AdminUserService.EmployeeNumberRequired)]
    [InlineData("   ", AdminUserService.EmployeeNumberRequired)]
    [InlineData("123", AdminUserService.EmployeeNumberFormat)]
    [InlineData("12a4", AdminUserService.EmployeeNumberFormat)]
    [InlineData("12 34", AdminUserService.EmployeeNumberFormat)]
    [InlineData("-1234", AdminUserService.EmployeeNumberFormat)]
    [InlineData("١٢٣٤", AdminUserService.EmployeeNumberFormat)]
    [InlineData("123456789012345678901", AdminUserService.EmployeeNumberFormat)]
    public async Task Create_InvalidEmployeeNumber_ThrowsAndSavesNothing(string? number, string expected)
    {
        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.CreateAsync(Admin, Request(number: number)));

        Assert.Equal(expected, exception.Message);
        Assert.Single(_repository.Users);
    }

    [Theory]
    [InlineData(null, AdminUserService.NameRequired)]
    [InlineData("  ", AdminUserService.NameRequired)]
    public async Task Create_WithoutName_ThrowsAndSavesNothing(string? name, string expected)
    {
        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.CreateAsync(Admin, Request(name: name)));

        Assert.Equal(expected, exception.Message);
        Assert.Single(_repository.Users);
    }

    [Fact]
    public async Task Create_NameAtTheLimitIsSaved_OneCharacterMoreIsNot()
    {
        await _service.CreateAsync(Admin, Request(number: "5002", name: new string('a', 100)));

        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.CreateAsync(Admin, Request(number: "5003", name: new string('a', 101))));

        Assert.Equal(AdminUserService.NameTooLong, exception.Message);
        Assert.Equal(2, _repository.Users.Count);
    }

    // Admin kan inte skapa en ruttansvarig eller ett admin-konto till, och inte heller en roll som inte finns.
    [Theory]
    [InlineData(null, AdminUserService.RoleRequired)]
    [InlineData(UserRole.RouteManager, AdminUserService.RoleNotAllowed)]
    [InlineData(UserRole.Admin, AdminUserService.RoleNotAllowed)]
    [InlineData((UserRole)99, AdminUserService.RoleNotAllowed)]
    public async Task Create_RoleOtherThanStaffOrShiftLeader_ThrowsAndSavesNothing(UserRole? role, string expected)
    {
        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.CreateAsync(Admin, Request(role: role)));

        Assert.Equal(expected, exception.Message);
        Assert.Single(_repository.Users);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(999)]
    public async Task Create_WithoutAnExistingWorkplace_ThrowsAndSavesNothing(int? workplaceId)
    {
        var exception = await Assert.ThrowsAsync<DomainException>(() => _service.CreateAsync(Admin, Request(workplaceId: workplaceId)));

        Assert.Equal(AdminUserService.WorkplaceRequired, exception.Message);
        Assert.Single(_repository.Users);
    }

    // ---- Andra kriteriet: anställningsnumret finns redan ----

    [Theory]
    [InlineData(TakenNumber)]
    [InlineData(" 5001 ")]
    public async Task Create_EmployeeNumberAlreadyExists_ThrowsConflictAndSavesNothing(string number)
    {
        var exception = await Assert.ThrowsAsync<ConflictException>(() => _service.CreateAsync(Admin, Request(number: number)));

        Assert.Equal(AdminUserService.EmployeeNumberTaken, exception.Message);
        Assert.Single(_repository.Users);
        Assert.Equal("hash:gammalt", _repository.Users.Single().PasswordHash);
    }

    // ---- Tredje kriteriet: listan har inga lösenord ----

    [Fact]
    public async Task GetUsers_Admin_ReturnsTheUsers()
    {
        var users = await _service.GetUsersAsync(Admin);

        Assert.Equal(TakenNumber, Assert.Single(users).EmployeeNumber);
    }

    // Läsmodellen har inget fält som kan bära ett lösenord eller en hash. Testet går rött om någon lägger till ett.
    [Fact]
    public void AdminUser_HasNoPropertyForPasswordOrHash()
    {
        var names = typeof(AdminUser).GetProperties().Select(property => property.Name).ToList();

        Assert.Equal(["Id", "EmployeeNumber", "Name", "Role", "WorkplaceName"], names);
    }

    [Fact]
    public async Task GetWorkplaces_Admin_ReturnsShipsAndTerminals()
    {
        var workplaces = await _service.GetWorkplacesAsync(Admin);

        Assert.Equal([WorkplaceType.Ship, WorkplaceType.Terminal], workplaces.Select(workplace => workplace.Type));
    }

    // ---- Fjärde kriteriet: bara admin ----

    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.ShiftLeader)]
    [InlineData(UserRole.RouteManager)]
    public async Task EveryMethod_AnyRoleButAdmin_ThrowsForbiddenAndSavesNothing(UserRole role)
    {
        var user = new CurrentUser(20, role, WorkplaceId: role == UserRole.RouteManager ? null : ShipId);

        var list = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetUsersAsync(user));
        var workplaces = await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetWorkplacesAsync(user));
        var create = await Assert.ThrowsAsync<ForbiddenException>(() => _service.CreateAsync(user, Request()));

        Assert.Equal(AdminUserService.OnlyAdmin, list.Message);
        Assert.Equal(AdminUserService.OnlyAdmin, workplaces.Message);
        Assert.Equal(AdminUserService.OnlyAdmin, create.Message);
        Assert.Single(_repository.Users);
    }

    // Behörigheten kontrolleras först: den som inte är admin får inte veta om ett nummer är upptaget.
    [Fact]
    public async Task Create_NotAdminWithATakenNumber_GetsForbiddenNotConflict()
    {
        var staff = new CurrentUser(20, UserRole.Staff, WorkplaceId: ShipId);

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CreateAsync(staff, Request(number: TakenNumber)));
    }

    // ---- Lösenordet ----

    [Fact]
    public void TemporaryPassword_HasFourGroupsOfFourCharactersFromTheAlphabet()
    {
        var password = TemporaryPassword.Generate();

        var groups = password.Split('-');
        Assert.Equal(4, groups.Length);
        Assert.All(groups, group => Assert.Equal(4, group.Length));
        Assert.All(password.Replace("-", ""), character => Assert.Contains(character, TemporaryPassword.Alphabet));
    }

    // Tusen lösenord i rad är alla olika. Det bevisar inte att slumpen är bra, men det fångar ett fast eller återanvänt värde.
    [Fact]
    public void TemporaryPassword_AThousandInARow_AreAllDifferent()
    {
        var passwords = Enumerable.Range(0, 1000).Select(_ => TemporaryPassword.Generate()).ToHashSet();

        Assert.Equal(1000, passwords.Count);
    }

    // Tecken som är lätta att blanda ihop finns inte med.
    [Fact]
    public void TemporaryPassword_AlphabetHasNoLookAlikes()
    {
        Assert.DoesNotContain(TemporaryPassword.Alphabet, character => "il o01".Contains(character));
    }

    // Låtsashasharen: "hashen" är lösenordet med "hash:" framför, så att testerna kan se vilket lösenord som hashades.
    private sealed class FakePasswordHasher : IPasswordHasher
    {
        public string Hash(string password) => "hash:" + password;

        public bool Verify(string passwordHash, string password) => passwordHash == "hash:" + password;
    }

    // Låtsasrepositoryt: två arbetsplatser och en lista med användare i minnet.
    private sealed class FakeAdminUserRepository : IAdminUserRepository
    {
        private static readonly AdminWorkplace[] Workplaces =
        [
            new(ShipId, "M/S Test", WorkplaceType.Ship),
            new(TerminalId, "Terminal Test", WorkplaceType.Terminal)
        ];

        public List<User> Users { get; } = [];

        public Task<IReadOnlyList<AdminUser>> GetUsersAsync() =>
            Task.FromResult<IReadOnlyList<AdminUser>>(Users
                .Select(user => new AdminUser(user.Id, user.EmployeeNumber, user.Name, user.Role, Workplaces.SingleOrDefault(workplace => workplace.Id == user.WorkplaceId)?.Name))
                .ToList());

        public Task<IReadOnlyList<AdminWorkplace>> GetWorkplacesAsync() => Task.FromResult<IReadOnlyList<AdminWorkplace>>(Workplaces);

        public Task<AdminWorkplace?> GetWorkplaceAsync(int workplaceId) => Task.FromResult(Workplaces.SingleOrDefault(workplace => workplace.Id == workplaceId));

        public Task<bool> EmployeeNumberExistsAsync(string employeeNumber) => Task.FromResult(Users.Any(user => user.EmployeeNumber == employeeNumber));

        public Task AddAsync(User user)
        {
            Users.Add(user);
            return Task.CompletedTask;
        }
    }
}
