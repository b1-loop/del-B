using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Exceptions;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// Testar POST /api/handovers/{id}/acknowledge genom hela kedjan: token, controller, HandoverService,
// regeln i Handover, databasen och felhanteringen. Testerna bevisar US-2.2, första kriteriet
// (det sparas vem som kvitterade och när), och att bara rätt mottagare får kvittera.
// Varje test får en egen värld med fartyg, konton och skift (se HandoverWorld).
// De som ska nekas utifrån är seed-datans konton: Anton (1002, skiftledare på M/S Nordvåg),
// Sara (3001, ruttansvarig) och admin (9001).
[Collection(ApiCollection.Name)]
public class AcknowledgeHandoverEndpointTests : IAsyncLifetime
{
    private readonly ApiFactory _factory;

    // Testets värld, och överlämningen som dess skiftledare har gjort till nästa skift. Sätts i InitializeAsync.
    private HandoverWorld _world = null!;
    private int _handoverId;

    public AcknowledgeHandoverEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        _world = await HandoverWorld.CreateAsync(_factory);
        _handoverId = await _world.HandOverAsync(_factory, "Tekniker kommer 06:00.");
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // US-2.2, första kriteriet: skiftledaren för nästa skift väljer "Kvittera", och det sparas vem som kvitterade
    // och när. Hens eget skift börjar först om flera timmar. Det går bra att kvittera ändå (beslut 48).
    [Fact]
    public async Task Acknowledge_LeaderOfTheReceivingShift_Returns204AndSavesWhoAndWhen()
    {
        var receiver = await _factory.CreateClientForAsync(_world.NextLeaderNumber);
        var before = DateTime.UtcNow;

        var response = await receiver.PostAsync($"/api/handovers/{_handoverId}/acknowledge", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var saved = await GetSavedAsync(_handoverId);
        Assert.Equal(_world.NextLeaderId, saved.AcknowledgedById);
        Assert.InRange(saved.AcknowledgedAt!.Value, before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));

        // Så: överlämningen väntar inte längre på mottagaren.
        var pending = await receiver.GetFromJsonAsync<JsonElement>("/api/handovers/pending");
        Assert.Empty(pending.EnumerateArray());
    }

    // Den första kvitteringen gäller. Ett andra försök får 400, och tiden från första gången står kvar.
    [Fact]
    public async Task Acknowledge_Twice_SecondReturns400AndTheFirstIsKept()
    {
        var receiver = await _factory.CreateClientForAsync(_world.NextLeaderNumber);
        await receiver.PostAsync($"/api/handovers/{_handoverId}/acknowledge", null);
        var first = await GetSavedAsync(_handoverId);

        var second = await receiver.PostAsync($"/api/handovers/{_handoverId}/acknowledge", null);

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        var problem = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Överlämningen är redan kvitterad.", problem.GetProperty("detail").GetString());
        Assert.Equal(first, await GetSavedAsync(_handoverId));
    }

    // Vem som kvitterar och när kommer från token och servern. Ett anrop som försöker bestämma dem har ingen verkan.
    [Fact]
    public async Task Acknowledge_RequestTriesToSetUserAndTime_UsesTokenAndServerClock()
    {
        var receiver = await _factory.CreateClientForAsync(_world.NextLeaderNumber);
        var before = DateTime.UtcNow;

        var response = await receiver.PostAsJsonAsync($"/api/handovers/{_handoverId}/acknowledge",
            new { acknowledgedById = _world.LeaderId, userId = 1, acknowledgedAt = "2020-01-01T00:00:00Z" });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var saved = await GetSavedAsync(_handoverId);
        Assert.Equal(_world.NextLeaderId, saved.AcknowledgedById);
        Assert.InRange(saved.AcknowledgedAt!.Value, before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
    }

    // Den som lämnade över kan inte kvittera sin egen överlämning.
    [Fact]
    public async Task Acknowledge_TheSender_Returns403AndNothingIsSaved()
    {
        var sender = await _factory.CreateClientForAsync(_world.LeaderNumber);

        var response = await sender.PostAsync($"/api/handovers/{_handoverId}/acknowledge", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertNotAcknowledgedAsync(_handoverId);
    }

    // En tredje skiftledare på samma fartyg kan inte kvittera: överlämningen gick till ett bestämt skift,
    // och det är inte hens. Att arbeta på samma arbetsplats räcker inte.
    [Fact]
    public async Task Acknowledge_AnotherLeaderOnTheSameShip_Returns403AndNothingIsSaved()
    {
        var other = await _factory.CreateClientForAsync(_world.OtherLeaderNumber);

        var response = await other.PostAsync($"/api/handovers/{_handoverId}/acknowledge", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertNotAcknowledgedAsync(_handoverId);
    }

    // Behörighetsmatrisen: en skiftledare från ett annat fartyg, den ruttansvariga och admin får inte kvittera.
    [Theory]
    [InlineData("1002")]
    [InlineData("3001")]
    [InlineData("9001")]
    public async Task Acknowledge_OutsidersAndOtherRoles_Returns403AndNothingIsSaved(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.PostAsync($"/api/handovers/{_handoverId}/acknowledge", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertNotAcknowledgedAsync(_handoverId);
    }

    // Personalen på fartyget kvitterar inte.
    [Fact]
    public async Task Acknowledge_StaffOnTheShip_Returns403AndNothingIsSaved()
    {
        var staff = await _factory.CreateClientForAsync(_world.StaffNumber);

        var response = await staff.PostAsync($"/api/handovers/{_handoverId}/acknowledge", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertNotAcknowledgedAsync(_handoverId);
    }

    // En överlämning som inte finns ger samma svar som en som är till någon annan,
    // så att svaret inte avslöjar vilka överlämningar som finns.
    [Fact]
    public async Task Acknowledge_HandoverDoesNotExist_ReturnsTheSame403AsForSomeoneElses()
    {
        var other = await _factory.CreateClientForAsync(_world.OtherLeaderNumber);

        var missing = await other.PostAsync($"/api/handovers/{int.MaxValue}/acknowledge", null);
        var notMine = await other.PostAsync($"/api/handovers/{_handoverId}/acknowledge", null);

        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, notMine.StatusCode);
        var missingProblem = await missing.Content.ReadFromJsonAsync<JsonElement>();
        var notMineProblem = await notMine.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(notMineProblem.GetProperty("detail").GetString(), missingProblem.GetProperty("detail").GetString());
    }

    // Utan token går det inte att kvittera (401).
    [Fact]
    public async Task Acknowledge_WithoutToken_Returns401AndNothingIsSaved()
    {
        var response = await _factory.CreateClient().PostAsync($"/api/handovers/{_handoverId}/acknowledge", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AssertNotAcknowledgedAsync(_handoverId);
    }

    // UC-3, felflöde 5a: inget nästa skift var inlagt. Då får en skiftledare på arbetsplatsen kvittera,
    // men inte avsändaren. Den första som kvitterar gäller, och nästa får 400.
    [Fact]
    public async Task Acknowledge_HandoverWithoutReceivingShift_AnyOtherLeaderOnTheWorkplaceCanAcknowledgeOnce()
    {
        var lonely = await HandoverWorld.CreateAsync(_factory, withLaterShifts: false);
        var handoverId = await lonely.HandOverAsync(_factory, "Ingen avlösare är inlagd.");
        var sender = await _factory.CreateClientForAsync(lonely.LeaderNumber);
        var first = await _factory.CreateClientForAsync(lonely.OtherLeaderNumber);
        var second = await _factory.CreateClientForAsync(lonely.NextLeaderNumber);

        // Avsändaren arbetar på arbetsplatsen men får inte kvittera sin egen.
        Assert.Equal(HttpStatusCode.Forbidden, (await sender.PostAsync($"/api/handovers/{handoverId}/acknowledge", null)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await first.PostAsync($"/api/handovers/{handoverId}/acknowledge", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await second.PostAsync($"/api/handovers/{handoverId}/acknowledge", null)).StatusCode);

        // Så: det är den första som står som den som kvitterade.
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var acknowledgedByNumber = await db.Handovers
            .Where(handover => handover.Id == handoverId)
            .Join(db.Users, handover => handover.AcknowledgedById, user => user.Id, (_, user) => user.EmployeeNumber)
            .SingleAsync();
        Assert.Equal(lonely.OtherLeaderNumber, acknowledgedByNumber);
    }

    // Två skiftledare kvitterar samma överlämning i samma ögonblick: en lyckas och den andra får 400.
    // Aldrig 500, och den som fick 204 är den som står sparad. Vem av dem som vinner spelar ingen roll.
    [Fact]
    public async Task Acknowledge_TwoLeadersAtTheSameTime_OneSucceedsAndTheOtherReturns400()
    {
        var lonely = await HandoverWorld.CreateAsync(_factory, withLaterShifts: false);
        var handoverId = await lonely.HandOverAsync(_factory, "Två kvitterar samtidigt.");
        var numbers = new[] { lonely.NextLeaderNumber, lonely.OtherLeaderNumber };
        var clients = new[] { await _factory.CreateClientForAsync(numbers[0]), await _factory.CreateClientForAsync(numbers[1]) };

        // Task.WhenAll startar båda anropen innan något av dem har fått svar.
        var responses = await Task.WhenAll(clients.Select(client => client.PostAsync($"/api/handovers/{handoverId}/acknowledge", null)));

        Assert.Equal(
            new[] { HttpStatusCode.NoContent, HttpStatusCode.BadRequest },
            responses.Select(response => response.StatusCode).OrderBy(code => code));

        // Så: den som fick 204 är den som står som kvitterare i databasen.
        var winnerNumber = numbers[Array.FindIndex(responses, response => response.StatusCode == HttpStatusCode.NoContent)];
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var winnerId = await db.Users.Where(user => user.EmployeeNumber == winnerNumber).Select(user => user.Id).SingleAsync();
        Assert.Equal(winnerId, (await GetSavedAsync(handoverId)).AcknowledgedById);
    }

    // Skyddsnätet bakom testet ovan, utan slump: två anrop hämtar samma okvitterade överlämning, och båda
    // kvitterar sin kopia. Den första sparas. Den andra stoppas av samtidighetsmarkören, och repositoryt
    // gör om databasfelet till samma DomainException som entiteten ger.
    [Fact]
    public async Task SaveAcknowledgement_SomeoneElseAcknowledgedInBetween_ThrowsDomainExceptionAndKeepsTheFirst()
    {
        var lonely = await HandoverWorld.CreateAsync(_factory, withLaterShifts: false);
        var handoverId = await lonely.HandOverAsync(_factory, "Två kopior.");
        int otherLeaderId;
        await using (var lookup = _factory.Services.CreateAsyncScope())
        {
            var db = lookup.ServiceProvider.GetRequiredService<AppDbContext>();
            otherLeaderId = await db.Users.Where(user => user.EmployeeNumber == lonely.OtherLeaderNumber).Select(user => user.Id).SingleAsync();
        }

        // Två "scope" motsvarar två anrop: var och en får sin egen DbContext och sin egen kopia av överlämningen.
        await using var firstScope = _factory.Services.CreateAsyncScope();
        await using var secondScope = _factory.Services.CreateAsyncScope();
        var firstRepository = firstScope.ServiceProvider.GetRequiredService<IHandoverRepository>();
        var secondRepository = secondScope.ServiceProvider.GetRequiredService<IHandoverRepository>();
        var firstCopy = await firstRepository.GetAddressedToAsync(handoverId, lonely.NextLeaderId, lonely.ShipId);
        var secondCopy = await secondRepository.GetAddressedToAsync(handoverId, otherLeaderId, lonely.ShipId);

        firstCopy!.Acknowledge(lonely.NextLeaderId, DateTime.UtcNow);
        await firstRepository.SaveChangesAsync();
        secondCopy!.Acknowledge(otherLeaderId, DateTime.UtcNow);

        var exception = await Assert.ThrowsAsync<DomainException>(() => secondRepository.SaveChangesAsync());

        Assert.Equal("Överlämningen är redan kvitterad.", exception.Message);
        Assert.Equal(lonely.NextLeaderId, (await GetSavedAsync(handoverId)).AcknowledgedById);
    }

    // Hjälpmetod: läser kvitteringen direkt ur databasen.
    private async Task<(int? AcknowledgedById, DateTime? AcknowledgedAt)> GetSavedAsync(int handoverId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.Handovers
            .Where(handover => handover.Id == handoverId)
            .Select(handover => new { handover.AcknowledgedById, handover.AcknowledgedAt })
            .SingleAsync();
        return (row.AcknowledgedById, row.AcknowledgedAt);
    }

    // Hjälpmetod: kontrollerar i databasen att överlämningen är okvitterad.
    private async Task AssertNotAcknowledgedAsync(int handoverId)
    {
        var saved = await GetSavedAsync(handoverId);
        Assert.Null(saved.AcknowledgedById);
        Assert.Null(saved.AcknowledgedAt);
    }
}
