using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// Testar GET /api/me/shift genom hela kedjan: token, controller, HandoverService och frågan mot databasen.
// Det är förvillkoret för US-2.1: skiftledaren måste ha ett pågående skift för att kunna lämna över.
//
// Klassen har en egen rutt, "Testrutt Skift", med fartyget "M/S Testskift" och fyra konton:
// 8001: skiftledare med ett skift som pågår nu (och ett som slutade i går),
// 8002: skiftledare vars skift börjar först när 8001:s slutar,
// 8003: skiftledare med ett pågående skift som redan är överlämnat (på ett eget fartyg, "M/S Testskift 2"),
// 8004: personal på fartyget.
[Collection(ApiCollection.Name)]
public class MyShiftEndpointTests : IAsyncLifetime
{
    private const string OnShiftNumber = "8001";
    private const string NextShiftNumber = "8002";
    private const string HandedOverNumber = "8003";
    private const string StaffNumber = "8004";

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _shipId;
    private int _ongoingShiftId;
    private int _handedOverShiftId;

    public MyShiftEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar testets rutt, fartyg, konton, skift och en överlämning om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var existing = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == OnShiftNumber);
        if (existing is not null)
        {
            var now = DateTime.UtcNow;
            _shipId = existing.WorkplaceId!.Value;
            _ongoingShiftId = await db.Shifts
                .Where(shift => shift.ShiftLeaderId == existing.Id && shift.StartsAt <= now && now < shift.EndsAt)
                .Select(shift => shift.Id).SingleAsync();
            _handedOverShiftId = await db.Handovers.Join(db.Users.Where(user => user.EmployeeNumber == HandedOverNumber),
                handover => handover.HandedOverById, user => user.Id, (handover, _) => handover.FromShiftId).SingleAsync();
            return;
        }

        var route = new Route("Testrutt Skift");
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testskift");
        var otherShip = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testskift 2");
        db.Workplaces.AddRange(ship, otherShip);
        await db.SaveChangesAsync();

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var passwordHash = hasher.Hash(ApiFactory.TestPassword);
        var onShift = new User(OnShiftNumber, "Testskift Nu", UserRole.ShiftLeader, ship.Id, passwordHash);
        var nextShift = new User(NextShiftNumber, "Testskift Sedan", UserRole.ShiftLeader, ship.Id, passwordHash);
        var handedOver = new User(HandedOverNumber, "Testskift Klar", UserRole.ShiftLeader, otherShip.Id, passwordHash);
        db.Users.AddRange(onShift, nextShift, handedOver,
            new User(StaffNumber, "Testskift Personal", UserRole.Staff, ship.Id, passwordHash));
        await db.SaveChangesAsync();

        // Skiften räknas från hela timmar, så att tiderna är lätta att läsa i en felutskrift.
        // Det pågående skiftet började för minst en timme sedan och slutar om minst fem timmar.
        var hour = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, DateTime.UtcNow.Day, DateTime.UtcNow.Hour, 0, 0, DateTimeKind.Utc);
        var ongoing = new Shift(ship.Id, onShift.Id, hour.AddHours(-1), hour.AddHours(6));
        var handedOverShift = new Shift(otherShip.Id, handedOver.Id, hour.AddHours(-1), hour.AddHours(6));
        db.Shifts.AddRange(
            // 8001 hade också ett skift i går. Det har slutat och ska inte räknas som pågående.
            new Shift(ship.Id, onShift.Id, hour.AddHours(-25), hour.AddHours(-18)),
            ongoing,
            // 8002 tar över när 8001:s skift slutar.
            new Shift(ship.Id, nextShift.Id, hour.AddHours(6), hour.AddHours(18)),
            handedOverShift);
        await db.SaveChangesAsync();

        // 8003 har redan lämnat över sitt skift. Det fanns inga öppna problem, så listan är tom.
        db.Handovers.Add(new Handover(handedOverShift.Id, toShiftId: null, handedOver.Id, "Lugnt skift.", hour.AddMinutes(-30), openIssueIds: []));
        await db.SaveChangesAsync();

        _shipId = ship.Id;
        _ongoingShiftId = ongoing.Id;
        _handedOverShiftId = handedOverShift.Id;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // Skiftledaren med ett pågående skift får just det skiftet, inte gårdagens, och det är inte överlämnat.
    [Fact]
    public async Task GetMyShift_ShiftLeaderDuringOwnShift_Returns200WithTheOngoingShift()
    {
        var client = await _factory.CreateClientForAsync(OnShiftNumber);

        var response = await client.GetAsync("/api/me/shift");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var shift = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(_ongoingShiftId, shift.GetProperty("id").GetInt32());
        Assert.Equal(_shipId, shift.GetProperty("workplaceId").GetInt32());
        Assert.False(shift.GetProperty("isHandedOver").GetBoolean());
        Assert.True(shift.GetProperty("startsAt").GetDateTime() <= DateTime.UtcNow);
        Assert.True(shift.GetProperty("endsAt").GetDateTime() > DateTime.UtcNow);
    }

    // Skiftledaren vars skift inte har börjat får 204 utan innehåll. Hen får inte kollegans skift,
    // fast de arbetar på samma fartyg.
    [Fact]
    public async Task GetMyShift_ShiftLeaderWhoseShiftHasNotStarted_Returns204()
    {
        var client = await _factory.CreateClientForAsync(NextShiftNumber);

        var response = await client.GetAsync("/api/me/shift");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
    }

    // Ett skift som redan har lämnats över syns fortfarande som pågående, men märkt som överlämnat.
    [Fact]
    public async Task GetMyShift_ShiftAlreadyHandedOver_ReturnsIsHandedOverTrue()
    {
        var client = await _factory.CreateClientForAsync(HandedOverNumber);

        var shift = await client.GetFromJsonAsync<JsonElement>("/api/me/shift");

        Assert.Equal(_handedOverShiftId, shift.GetProperty("id").GetInt32());
        Assert.True(shift.GetProperty("isHandedOver").GetBoolean());
    }

    // Behörighetsmatrisen: personal, ruttansvarig och admin har inga skift att lämna över och får 403.
    [Theory]
    [InlineData(StaffNumber)]
    [InlineData("3001")]
    [InlineData("9001")]
    public async Task GetMyShift_AnyOtherRole_Returns403(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.GetAsync("/api/me/shift");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Utan token går det inte att fråga efter något skift (401).
    [Fact]
    public async Task GetMyShift_WithoutToken_Returns401()
    {
        var response = await _factory.CreateClient().GetAsync("/api/me/shift");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Testdatan: M/S Nordvåg har två skiftledare, Anton (1002) på dagen och Maja (1003) på natten.
    // Vid varje tidpunkt har exakt en av dem ett pågående skift, så en får 200 och den andra 204.
    // Det är det som gör att appen alltid går att visa upp, oavsett tid på dygnet.
    [Fact]
    public async Task GetMyShift_SeededShiftLeadersOnTheShip_ExactlyOneIsOnShift()
    {
        var anton = await _factory.CreateClientForAsync("1002");
        var maja = await _factory.CreateClientForAsync("1003");

        var statusCodes = new[]
        {
            (await anton.GetAsync("/api/me/shift")).StatusCode,
            (await maja.GetAsync("/api/me/shift")).StatusCode
        };

        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.NoContent }, statusCodes.OrderBy(code => code));
    }
}
