using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Exceptions;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// Testar POST /api/shifts/{id}/handover genom hela kedjan: token, controller, HandoverService, reglerna i
// Shift och Handover, databasen och felhanteringen. Testerna bevisar US-2.1 (lämna över skiftet) och KF-7
// (alla öppna problem följer med, inget kan väljas bort).
//
// Ett skift kan bara lämnas över en gång. Därför får varje test en egen uppsättning ("värld"): ett eget fartyg
// med personal, en skiftledare med ett pågående skift och en skiftledare som har nästa skift.
// Kontona får nummer från 8101 och uppåt, tre per värld.
// De som ska nekas utifrån är seed-datans konton: Anton (1002, skiftledare på M/S Nordvåg),
// Sara (3001, ruttansvarig) och admin (9001).
[Collection(ApiCollection.Name)]
public class HandOverEndpointTests : IAsyncLifetime
{
    // Räknare för kontonummer. "static" gör att den delas av alla tester i klassen, så att inget nummer används två gånger.
    private static int _lastEmployeeNumber = 8100;

    // Lösenordets hash räknas ut en gång och återanvänds. Att hasha är långsamt med flit.
    private static string? _passwordHash;

    private readonly ApiFactory _factory;

    // Testets värld. Sätts i InitializeAsync.
    private World _world = null!;

    public HandOverEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Allt ett test behöver veta om sin värld.
    private record World(
        int ShipId,
        string StaffNumber,
        string LeaderNumber,
        string NextLeaderNumber,
        int LeaderId,
        // Skiftledarens skift som slutade i går.
        int EndedShiftId,
        // Skiftledarens skift som pågår nu. Det är det som lämnas över.
        int OngoingShiftId,
        // Nästa skift på fartyget, som den andra skiftledaren har. Null om världen skapades utan.
        int? NextShiftId,
        // Skiftledarens eget skift längre fram, som inte har börjat.
        int? LaterShiftId);

    // xUnit skapar en ny instans av testklassen för varje test, så varje test får en ny värld.
    public async Task InitializeAsync()
    {
        _world = await CreateWorldAsync(withLaterShifts: true);
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // US-2.1, första och andra kriteriet: skiftledaren lämnar över med en kommentar. Alla öppna problem följer med,
    // och överlämningen sparas med tid och vem som lämnade över. Problemen är fortfarande öppna efteråt.
    [Fact]
    public async Task HandOver_ShiftLeaderWithOpenIssues_Returns201AndAllOpenIssuesFollow()
    {
        var leader = await _factory.CreateClientForAsync(_world.LeaderNumber);
        var firstId = await LogIssueAsync("Överhytt 1");
        var secondId = await LogIssueAsync("Överhytt 2");

        // Ett tredje problem stängs före överlämningen. Det är inte öppet och ska inte följa med.
        var closedId = await LogIssueAsync("Överhytt 3");
        var closing = await leader.PostAsJsonAsync($"/api/issues/{closedId}/close", new { status = "Resolved", comment = "Lagat.", version = 1 });
        Assert.Equal(HttpStatusCode.NoContent, closing.StatusCode);
        var before = DateTime.UtcNow;

        var response = await HandOverAsync(leader, _world.OngoingShiftId, "  Tekniker kommer 06:00.  ");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var handoverId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        // Så: överlämningen är sparad med rätt skift, mottagare, person, tid och kommentar.
        var saved = Assert.Single(await GetHandoversAsync(_world.OngoingShiftId));
        Assert.Equal(handoverId, saved.Id);
        Assert.Equal(_world.NextShiftId, saved.ToShiftId);
        Assert.Equal(_world.LeaderId, saved.HandedOverById);
        Assert.InRange(saved.HandedOverAt, before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
        Assert.Equal("Tekniker kommer 06:00.", saved.Comment);
        Assert.False(saved.IsAcknowledged);

        // Så: precis de två öppna problemen följde med. Inte det stängda, och inga från andra arbetsplatser.
        Assert.Equal(new[] { firstId, secondId }, saved.Issues.Select(issue => issue.IssueId).OrderBy(id => id));

        // Så: problemen är kvar som öppna. En överlämning stänger ingenting.
        var open = await leader.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_world.ShipId}/issues");
        Assert.Equal(new[] { firstId, secondId }, open.EnumerateArray().Select(item => item.GetProperty("id").GetInt32()).OrderBy(id => id));

        // Så: skiftet visas nu som överlämnat.
        var shift = await leader.GetFromJsonAsync<JsonElement>("/api/me/shift");
        Assert.True(shift.GetProperty("isHandedOver").GetBoolean());
    }

    // US-2.1, tredje kriteriet: det finns inga öppna problem. Det går att lämna över med bara en kommentar.
    [Fact]
    public async Task HandOver_NoOpenIssues_Returns201WithOnlyTheComment()
    {
        var leader = await _factory.CreateClientForAsync(_world.LeaderNumber);

        var response = await HandOverAsync(leader, _world.OngoingShiftId, "Lugnt skift, inget att rapportera.");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = Assert.Single(await GetHandoversAsync(_world.OngoingShiftId));
        Assert.Empty(saved.Issues);
        Assert.Equal("Lugnt skift, inget att rapportera.", saved.Comment);
    }

    // KF-7: inget kan väljas bort. Ett anrop som försöker välja ut ett enda problem, och som försöker bestämma
    // vem som lämnar över, när och till vilket skift, har ingen verkan. Alla öppna problem följer med ändå.
    [Fact]
    public async Task HandOver_RequestTriesToChooseIssuesUserTimeAndReceiver_IsIgnored()
    {
        var leader = await _factory.CreateClientForAsync(_world.LeaderNumber);
        var firstId = await LogIssueAsync("Överhytt 4");
        var secondId = await LogIssueAsync("Överhytt 5");
        var before = DateTime.UtcNow;

        var response = await PostJsonAsync(leader, _world.OngoingShiftId,
            $$"""{ "comment": "Allt med.", "issueIds": [{{firstId}}], "openIssueIds": [{{firstId}}], "handedOverById": 1, "handedOverAt": "2020-01-01T00:00:00Z", "toShiftId": {{_world.EndedShiftId}} }""");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = Assert.Single(await GetHandoversAsync(_world.OngoingShiftId));
        Assert.Equal(new[] { firstId, secondId }, saved.Issues.Select(issue => issue.IssueId).OrderBy(id => id));
        Assert.Equal(_world.LeaderId, saved.HandedOverById);
        Assert.InRange(saved.HandedOverAt, before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
        Assert.Equal(_world.NextShiftId, saved.ToShiftId);
    }

    // Kommentaren krävs, även när det finns öppna problem. Utan den sparas ingenting.
    [Theory]
    [InlineData("""{ "comment": "" }""")]
    [InlineData("""{ "comment": "   " }""")]
    [InlineData("""{ }""")]
    public async Task HandOver_EmptyComment_Returns400AndNothingIsSaved(string json)
    {
        var leader = await _factory.CreateClientForAsync(_world.LeaderNumber);
        await LogIssueAsync("Överhytt 6");

        var response = await PostJsonAsync(leader, _world.OngoingShiftId, json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Skriv en kommentar till nästa skift.", problem.GetProperty("detail").GetString());
        Assert.Empty(await GetHandoversAsync(_world.OngoingShiftId));
    }

    // Ett skift lämnas över en gång. Det andra försöket får 400, och den första överlämningen står kvar orörd.
    [Fact]
    public async Task HandOver_SameShiftTwice_SecondReturns400AndTheFirstIsKept()
    {
        var leader = await _factory.CreateClientForAsync(_world.LeaderNumber);
        var first = await HandOverAsync(leader, _world.OngoingShiftId, "Första.");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await HandOverAsync(leader, _world.OngoingShiftId, "Andra.");

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        var problem = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Skiftet är redan överlämnat.", problem.GetProperty("detail").GetString());
        Assert.Equal("Första.", Assert.Single(await GetHandoversAsync(_world.OngoingShiftId)).Comment);
    }

    // Två anrop för samma skift i samma ögonblick: ett lyckas och det andra får 400. Aldrig 500, och aldrig två
    // överlämningar. Vilket av anropen som vinner spelar ingen roll.
    [Fact]
    public async Task HandOver_TwoRequestsAtTheSameTime_OneSucceedsAndTheOtherReturns400()
    {
        var leader = await _factory.CreateClientForAsync(_world.LeaderNumber);

        // Task.WhenAll startar båda anropen innan något av dem har fått svar.
        var responses = await Task.WhenAll(
            HandOverAsync(leader, _world.OngoingShiftId, "Samtidigt 1."),
            HandOverAsync(leader, _world.OngoingShiftId, "Samtidigt 2."));

        Assert.Equal(
            new[] { HttpStatusCode.Created, HttpStatusCode.BadRequest },
            responses.Select(response => response.StatusCode).OrderBy(code => code));
        Assert.Single(await GetHandoversAsync(_world.OngoingShiftId));
    }

    // Skyddsnätet bakom testet ovan, utan slump: om en andra överlämning för samma skift ändå når databasen
    // stoppar det unika indexet den, och repositoryt gör om databasfelet till samma DomainException som kontrollen ger.
    [Fact]
    public async Task AddHandover_SecondForTheSameShift_ThrowsDomainExceptionInsteadOfDatabaseError()
    {
        // Två "scope" motsvarar två anrop: var och en får sin egen DbContext.
        await using var firstScope = _factory.Services.CreateAsyncScope();
        await using var secondScope = _factory.Services.CreateAsyncScope();
        var firstRepository = firstScope.ServiceProvider.GetRequiredService<IHandoverRepository>();
        var secondRepository = secondScope.ServiceProvider.GetRequiredService<IHandoverRepository>();
        await firstRepository.AddAsync(new Handover(_world.OngoingShiftId, _world.NextShiftId, _world.LeaderId, "Första.", DateTime.UtcNow, []));

        var exception = await Assert.ThrowsAsync<DomainException>(() => secondRepository.AddAsync(
            new Handover(_world.OngoingShiftId, _world.NextShiftId, _world.LeaderId, "Andra.", DateTime.UtcNow, [])));

        Assert.Equal("Skiftet är redan överlämnat.", exception.Message);
        Assert.Equal("Första.", Assert.Single(await GetHandoversAsync(_world.OngoingShiftId)).Comment);
    }

    // UC-3, felflöde 4a: skiftledaren för nästa skift arbetar på samma fartyg men försöker lämna över
    // kollegans skift. Det nekas med 403, och ingenting sparas.
    [Fact]
    public async Task HandOver_AnotherShiftLeaderOnTheSameShip_Returns403AndNothingIsSaved()
    {
        var colleague = await _factory.CreateClientForAsync(_world.NextLeaderNumber);

        var response = await HandOverAsync(colleague, _world.OngoingShiftId, "Jag tar det åt hen.");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await GetHandoversAsync(_world.OngoingShiftId));
    }

    // Behörighetsmatrisen: en skiftledare från ett annat fartyg, den ruttansvariga och admin får inte lämna över skiftet.
    [Theory]
    [InlineData("1002")]
    [InlineData("3001")]
    [InlineData("9001")]
    public async Task HandOver_OutsidersAndOtherRoles_Returns403AndNothingIsSaved(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await HandOverAsync(client, _world.OngoingShiftId, "Försöker ändå.");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await GetHandoversAsync(_world.OngoingShiftId));
    }

    // Personalen på fartyget ser problemen men lämnar inte över skiftet.
    [Fact]
    public async Task HandOver_StaffOnTheShip_Returns403AndNothingIsSaved()
    {
        var staff = await _factory.CreateClientForAsync(_world.StaffNumber);

        var response = await HandOverAsync(staff, _world.OngoingShiftId, "Försöker ändå.");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await GetHandoversAsync(_world.OngoingShiftId));
    }

    // Ett skift som inte finns ger samma svar som någon annans skift, så att svaret inte avslöjar vilka skift som finns.
    [Fact]
    public async Task HandOver_ShiftDoesNotExist_ReturnsTheSame403AsForAnotherLeadersShift()
    {
        var colleague = await _factory.CreateClientForAsync(_world.NextLeaderNumber);

        var missing = await HandOverAsync(colleague, int.MaxValue, "Finns det här skiftet?");
        var notMine = await HandOverAsync(colleague, _world.OngoingShiftId, "Finns det här skiftet?");

        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, notMine.StatusCode);
        var missingProblem = await missing.Content.ReadFromJsonAsync<JsonElement>();
        var notMineProblem = await notMine.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(notMineProblem.GetProperty("detail").GetString(), missingProblem.GetProperty("detail").GetString());
    }

    // Beslutet "bara medan skiftet pågår": gårdagens skift, som har slutat, kan inte lämnas över i efterhand.
    [Fact]
    public async Task HandOver_OwnShiftThatHasEnded_Returns400AndNothingIsSaved()
    {
        var leader = await _factory.CreateClientForAsync(_world.LeaderNumber);

        var response = await HandOverAsync(leader, _world.EndedShiftId, "Glömde lämna över i går.");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetHandoversAsync(_world.EndedShiftId));
    }

    // Och ett eget skift som inte har börjat kan inte lämnas över i förväg.
    [Fact]
    public async Task HandOver_OwnShiftThatHasNotStarted_Returns400AndNothingIsSaved()
    {
        var leader = await _factory.CreateClientForAsync(_world.LeaderNumber);

        var response = await HandOverAsync(leader, _world.LaterShiftId!.Value, "Lämnar över i förväg.");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetHandoversAsync(_world.LaterShiftId.Value));
    }

    // UC-3, felflöde 5a: inget nästa skift är inlagt på fartyget. Överlämningen sparas ändå, utan mottagande skift.
    [Fact]
    public async Task HandOver_NoNextShiftOnTheWorkplace_Returns201WithoutReceivingShift()
    {
        var lonely = await CreateWorldAsync(withLaterShifts: false);
        var leader = await _factory.CreateClientForAsync(lonely.LeaderNumber);

        var response = await HandOverAsync(leader, lonely.OngoingShiftId, "Ingen avlösare är inlagd.");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null(Assert.Single(await GetHandoversAsync(lonely.OngoingShiftId)).ToShiftId);
    }

    // Utan token går det inte att lämna över något (401).
    [Fact]
    public async Task HandOver_WithoutToken_Returns401AndNothingIsSaved()
    {
        var response = await HandOverAsync(_factory.CreateClient(), _world.OngoingShiftId, "Anonym.");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await GetHandoversAsync(_world.OngoingShiftId));
    }

    // Hjälpmetod: skapar en värld med eget fartyg, tre konton och skift.
    private async Task<World> CreateWorldAsync(bool withLaterShifts)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Interlocked.Increment räknar upp och lämnar tillbaka det nya värdet i ett enda, odelbart steg.
        var staffNumber = Interlocked.Increment(ref _lastEmployeeNumber).ToString();
        var leaderNumber = Interlocked.Increment(ref _lastEmployeeNumber).ToString();
        var nextLeaderNumber = Interlocked.Increment(ref _lastEmployeeNumber).ToString();

        var route = new Route($"Testrutt Överlämning {staffNumber}");
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var ship = new Workplace(route.Id, WorkplaceType.Ship, $"M/S Testöver {staffNumber}");
        db.Workplaces.Add(ship);
        await db.SaveChangesAsync();

        _passwordHash ??= scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(ApiFactory.TestPassword);
        var leader = new User(leaderNumber, "Testledare Över", UserRole.ShiftLeader, ship.Id, _passwordHash);
        var nextLeader = new User(nextLeaderNumber, "Testledare Nästa", UserRole.ShiftLeader, ship.Id, _passwordHash);
        db.Users.AddRange(new User(staffNumber, "Testpersonal Över", UserRole.Staff, ship.Id, _passwordHash), leader, nextLeader);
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
            // Det läggs in först, så att testet visar att det är det närmaste skiftet som väljs och inte det med lägst id.
            later = new Shift(ship.Id, leader.Id, hour.AddHours(18), hour.AddHours(30));
            db.Shifts.Add(later);
            await db.SaveChangesAsync();
            next = new Shift(ship.Id, nextLeader.Id, hour.AddHours(6), hour.AddHours(18));
            db.Shifts.Add(next);
        }

        await db.SaveChangesAsync();

        return new World(ship.Id, staffNumber, leaderNumber, nextLeaderNumber, leader.Id, ended.Id, ongoing.Id, next?.Id, later?.Id);
    }

    // Hjälpmetod: loggar ett problem på testets fartyg som fartygets personal och lämnar tillbaka dess id.
    private async Task<int> LogIssueAsync(string location)
    {
        var staff = await _factory.CreateClientForAsync(_world.StaffNumber);
        var categories = await staff.GetFromJsonAsync<JsonElement>("/api/categories");
        var categoryId = categories.EnumerateArray().First().GetProperty("id").GetInt32();

        var response = await staff.PostAsJsonAsync($"/api/workplaces/{_world.ShipId}/issues", new
        {
            categoryId,
            location,
            description = "Testbeskrivning."
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    // Hjälpmetod: skickar ett anrop för att lämna över ett skift.
    private static Task<HttpResponseMessage> HandOverAsync(HttpClient client, int shiftId, string comment)
    {
        return client.PostAsJsonAsync($"/api/shifts/{shiftId}/handover", new { comment });
    }

    // Hjälpmetod: skickar en färdig JSON-text, för anrop som saknar fält eller har fält som inte ska finnas.
    private static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, int shiftId, string json)
    {
        return client.PostAsync($"/api/shifts/{shiftId}/handover", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));
    }

    // Hjälpmetod: läser överlämningarna från ett skift direkt ur databasen, med problemen som följde med.
    private async Task<List<Handover>> GetHandoversAsync(int fromShiftId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Handovers
            .AsNoTracking()
            // Include hämtar raderna i kopplingstabellen tillsammans med överlämningen.
            .Include(handover => handover.Issues)
            .Where(handover => handover.FromShiftId == fromShiftId)
            .ToListAsync();
    }
}
