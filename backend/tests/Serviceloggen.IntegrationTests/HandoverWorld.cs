using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// En egen uppsättning testdata ("värld") för tester av överlämning: ett eget fartyg med personal,
// en skiftledare med ett pågående skift, en skiftledare som har nästa skift och en tredje skiftledare
// som inte har något skift alls.
// Ett skift kan bara lämnas över en gång, och testerna delar databas. Därför skapar varje test en ny värld,
// så att inget test påverkas av vad ett annat har lämnat över eller kvitterat.
// Klassen används av flera testklasser. Kontona får nummer från 81001 och uppåt, fyra per värld.
public record HandoverWorld(
    int ShipId,
    string StaffNumber,
    // Skiftledaren som har det pågående skiftet. Det är hen som lämnar över.
    string LeaderNumber,
    // Skiftledaren som har nästa skift, och alltså är mottagare.
    string NextLeaderNumber,
    // En tredje skiftledare på samma fartyg, utan skift. Hen är varken avsändare eller mottagare.
    string OtherLeaderNumber,
    int LeaderId,
    int NextLeaderId,
    // Skiftledarens skift som slutade i går.
    int EndedShiftId,
    // Skiftledarens skift som pågår nu.
    int OngoingShiftId,
    // Nästa skift på fartyget. Null om världen skapades utan senare skift.
    int? NextShiftId,
    // Skiftledarens eget skift längre fram, som inte har börjat. Null om världen skapades utan senare skift.
    int? LaterShiftId)
{
    // Namnen på de två skiftledarna, så att testerna kan kontrollera vad som visas.
    public const string LeaderName = "Testledare Över";
    public const string NextLeaderName = "Testledare Nästa";

    // Räknare för kontonummer. "static" gör att den delas av alla tester, så att inget nummer används två gånger.
    private static int _lastEmployeeNumber = 81000;

    // Lösenordets hash räknas ut en gång och återanvänds. Att hasha är långsamt med flit.
    private static string? _passwordHash;

    // Skapar en ny värld i testdatabasen. Med "withLaterShifts: false" finns bara det pågående skiftet
    // och gårdagens, alltså inget nästa skift att lämna över till (UC-3, felflöde 5a).
    public static async Task<HandoverWorld> CreateAsync(ApiFactory factory, bool withLaterShifts = true)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Interlocked.Increment räknar upp och lämnar tillbaka det nya värdet i ett enda, odelbart steg.
        var staffNumber = Interlocked.Increment(ref _lastEmployeeNumber).ToString();
        var leaderNumber = Interlocked.Increment(ref _lastEmployeeNumber).ToString();
        var nextLeaderNumber = Interlocked.Increment(ref _lastEmployeeNumber).ToString();
        var otherLeaderNumber = Interlocked.Increment(ref _lastEmployeeNumber).ToString();

        var route = new Route($"Testrutt Överlämning {staffNumber}");
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, $"M/S Testöver {staffNumber}");
        db.Workplaces.Add(ship);
        await db.SaveChangesAsync();

        _passwordHash ??= scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(ApiFactory.TestPassword);
        var leader = new User(leaderNumber, LeaderName, UserRole.ShiftLeader, ship.Id, _passwordHash);
        var nextLeader = new User(nextLeaderNumber, NextLeaderName, UserRole.ShiftLeader, ship.Id, _passwordHash);
        db.Users.AddRange(
            new User(staffNumber, "Testpersonal Över", UserRole.Staff, ship.Id, _passwordHash),
            leader,
            nextLeader,
            new User(otherLeaderNumber, "Testledare Tredje", UserRole.ShiftLeader, ship.Id, _passwordHash));
        await db.SaveChangesAsync();

        // Skiften räknas från hela timmar. Det pågående började för minst en timme sedan och slutar om minst fem.
        var now = DateTime.UtcNow;
        var hour = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc);
        var ended = new Shift(ship.Id, leader.Id, hour.AddHours(-25), hour.AddHours(-18));
        var ongoing = new Shift(ship.Id, leader.Id, hour.AddHours(-1), hour.AddHours(6));
        db.Shifts.AddRange(ended, ongoing);

        Shift? next = null;
        Shift? later = null;
        if (withLaterShifts)
        {
            // Nästa skift börjar när det pågående slutar. Skiftet därefter är skiftledarens eget igen.
            // Det läggs in först, så att testerna visar att det är det närmaste skiftet som väljs och inte det med lägst id.
            later = new Shift(ship.Id, leader.Id, hour.AddHours(18), hour.AddHours(30));
            db.Shifts.Add(later);
            await db.SaveChangesAsync();
            next = new Shift(ship.Id, nextLeader.Id, hour.AddHours(6), hour.AddHours(18));
            db.Shifts.Add(next);
        }

        await db.SaveChangesAsync();

        return new HandoverWorld(ship.Id, staffNumber, leaderNumber, nextLeaderNumber, otherLeaderNumber,
            leader.Id, nextLeader.Id, ended.Id, ongoing.Id, next?.Id, later?.Id);
    }

    // Loggar ett problem på världens fartyg som fartygets personal, genom API:t, och lämnar tillbaka dess id.
    public async Task<int> LogIssueAsync(ApiFactory factory, string location)
    {
        var staff = await factory.CreateClientForAsync(StaffNumber);
        var categories = await staff.GetFromJsonAsync<JsonElement>("/api/categories");
        var categoryId = categories.EnumerateArray().First().GetProperty("id").GetInt32();

        var response = await staff.PostAsJsonAsync($"/api/workplaces/{ShipId}/issues", new
        {
            categoryId,
            severity = "Medium",
            location,
            description = "Testbeskrivning."
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    // Lämnar över det pågående skiftet som världens skiftledare, genom API:t, och lämnar tillbaka överlämningens id.
    public async Task<int> HandOverAsync(ApiFactory factory, string comment)
    {
        var leader = await factory.CreateClientForAsync(LeaderNumber);

        var response = await leader.PostAsJsonAsync($"/api/shifts/{OngoingShiftId}/handover", new { comment });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }
}
