using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// Testar GET /api/handovers/pending genom hela kedjan: token, controller, HandoverService och frågan mot databasen.
// Testerna bevisar regeln för vem en överlämning väntar på (US-2.2, UC-4 steg 1 och 2, UC-3 felflöde 5a),
// och att ingen annan får se den.
// Varje test får en egen värld med fartyg, konton och skift (se HandoverWorld).
// De som ska nekas eller inte se något utifrån är seed-datans konton: Anton (1002, skiftledare på M/S Nordvåg),
// Sara (3001, ruttansvarig) och admin (9001).
[Collection(ApiCollection.Name)]
public class PendingHandoversEndpointTests : IAsyncLifetime
{
    private readonly ApiFactory _factory;

    // Testets värld. Sätts i InitializeAsync.
    private HandoverWorld _world = null!;

    public PendingHandoversEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        _world = await HandoverWorld.CreateAsync(_factory);
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // UC-4 steg 1 och 2: skiftledaren för nästa skift ser överlämningen, med kommentaren, vem som lämnade över
    // och när, och de öppna problemen. Den är inte kvitterad.
    [Fact]
    public async Task GetPending_LeaderOfTheReceivingShift_SeesTheHandoverWithCommentSenderTimeAndIssues()
    {
        var firstId = await _world.LogIssueAsync(_factory, "Väntehytt 1");
        var secondId = await _world.LogIssueAsync(_factory, "Väntehytt 2");
        var before = DateTime.UtcNow;
        var handoverId = await _world.HandOverAsync(_factory, "Tekniker kommer 06:00.");

        var pending = await GetPendingAsync(_world.NextLeaderNumber);

        var handover = Assert.Single(pending);
        Assert.Equal(handoverId, handover.GetProperty("id").GetInt32());
        Assert.Equal("Tekniker kommer 06:00.", handover.GetProperty("comment").GetString());
        Assert.Equal(HandoverWorld.LeaderName, handover.GetProperty("handedOverByName").GetString());
        Assert.InRange(handover.GetProperty("handedOverAt").GetDateTime(), before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
        Assert.Equal(JsonValueKind.Null, handover.GetProperty("acknowledgedByName").ValueKind);
        Assert.Equal(JsonValueKind.Null, handover.GetProperty("acknowledgedAt").ValueKind);

        // Problemen kommer äldst först, med plats, kategori och status.
        var issues = handover.GetProperty("issues").EnumerateArray().ToList();
        Assert.Equal(new[] { firstId, secondId }, issues.Select(issue => issue.GetProperty("id").GetInt32()));
        Assert.Equal("Väntehytt 1", issues[0].GetProperty("location").GetString());
        Assert.False(string.IsNullOrEmpty(issues[0].GetProperty("categoryName").GetString()));
        Assert.Equal("Open", issues[0].GetProperty("status").GetString());
        Assert.False(issues[0].GetProperty("isRecurring").GetBoolean());
    }

    // Den som lämnade över ser inte sin egen överlämning bland dem som väntar på kvittering.
    [Fact]
    public async Task GetPending_TheSender_DoesNotSeeTheirOwnHandover()
    {
        await _world.HandOverAsync(_factory, "Från mig.");

        Assert.Empty(await GetPendingAsync(_world.LeaderNumber));
    }

    // En tredje skiftledare på samma fartyg ser den inte heller: överlämningen gick till ett bestämt skift,
    // och det är inte hens. Att arbeta på samma arbetsplats räcker inte.
    [Fact]
    public async Task GetPending_AnotherLeaderOnTheSameShip_DoesNotSeeAHandoverToSomeoneElsesShift()
    {
        await _world.HandOverAsync(_factory, "Till nästa skift.");

        Assert.Empty(await GetPendingAsync(_world.OtherLeaderNumber));
    }

    // UC-3, felflöde 5a: inget nästa skift var inlagt. Då visas överlämningen för skiftledarna på arbetsplatsen,
    // men inte för avsändaren och inte för en skiftledare på ett annat fartyg.
    [Fact]
    public async Task GetPending_HandoverWithoutReceivingShift_IsSeenByTheLeadersOnTheWorkplaceOnly()
    {
        var lonely = await HandoverWorld.CreateAsync(_factory, withLaterShifts: false);
        var handoverId = await lonely.HandOverAsync(_factory, "Ingen avlösare är inlagd.");

        Assert.Equal(handoverId, Assert.Single(await GetPendingAsync(lonely.NextLeaderNumber)).GetProperty("id").GetInt32());
        Assert.Equal(handoverId, Assert.Single(await GetPendingAsync(lonely.OtherLeaderNumber)).GetProperty("id").GetInt32());
        Assert.Empty(await GetPendingAsync(lonely.LeaderNumber));

        // Anton är skiftledare på M/S Nordvåg. Han ser inte överlämningen från ett annat fartyg.
        var seenByAnton = (await GetPendingAsync("1002")).Select(handover => handover.GetProperty("id").GetInt32());
        Assert.DoesNotContain(handoverId, seenByAnton);

        // Och skiftledarna i en annan värld, alltså på ett annat fartyg, ser den inte heller.
        Assert.Empty(await GetPendingAsync(_world.NextLeaderNumber));
    }

    // En kvitterad överlämning väntar inte längre på någon.
    [Fact]
    public async Task GetPending_AcknowledgedHandover_IsNoLongerListed()
    {
        var handoverId = await _world.HandOverAsync(_factory, "Ska kvitteras.");
        Assert.Single(await GetPendingAsync(_world.NextLeaderNumber));

        // Kvitteringen görs direkt i databasen, eftersom testet bara gäller listan. Endpointen för att kvittera har egna tester.
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var handover = await db.Handovers.SingleAsync(handover => handover.Id == handoverId);
            handover.Acknowledge(_world.NextLeaderId, DateTime.UtcNow);
            await db.SaveChangesAsync();
        }

        Assert.Empty(await GetPendingAsync(_world.NextLeaderNumber));
    }

    // Listan med problem är en ögonblicksbild från överlämningen. Ett problem som stängs efteråt står kvar,
    // med sin nya status. Ett problem som loggas efteråt kommer inte med.
    [Fact]
    public async Task GetPending_IssueClosedAndIssueLoggedAfterTheHandover_ListIsTheSnapshotWithCurrentStatus()
    {
        var issueId = await _world.LogIssueAsync(_factory, "Väntehytt 3");
        await _world.HandOverAsync(_factory, "Ett problem följer med.");

        var leader = await _factory.CreateClientForAsync(_world.LeaderNumber);
        var closing = await leader.PostAsJsonAsync($"/api/issues/{issueId}/close", new { status = "Resolved", comment = "Lagat.", version = 1 });
        Assert.Equal(HttpStatusCode.NoContent, closing.StatusCode);
        await _world.LogIssueAsync(_factory, "Väntehytt 4");

        var handover = Assert.Single(await GetPendingAsync(_world.NextLeaderNumber));

        var issue = Assert.Single(handover.GetProperty("issues").EnumerateArray());
        Assert.Equal(issueId, issue.GetProperty("id").GetInt32());
        Assert.Equal("Resolved", issue.GetProperty("status").GetString());
    }

    // En överlämning utan problem har en tom lista, inte ett saknat fält.
    [Fact]
    public async Task GetPending_HandoverWithoutIssues_HasAnEmptyIssueList()
    {
        await _world.HandOverAsync(_factory, "Lugnt skift.");

        var handover = Assert.Single(await GetPendingAsync(_world.NextLeaderNumber));

        Assert.Empty(handover.GetProperty("issues").EnumerateArray());
    }

    // Inget väntar: svaret är 200 med en tom lista.
    [Fact]
    public async Task GetPending_NothingWaiting_Returns200WithEmptyList()
    {
        var client = await _factory.CreateClientForAsync(_world.NextLeaderNumber);

        var response = await client.GetAsync("/api/handovers/pending");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync());
    }

    // Behörighetsmatrisen: bara skiftledare kvitterar. Den ruttansvariga och admin får 403.
    [Theory]
    [InlineData("3001")]
    [InlineData("9001")]
    public async Task GetPending_RouteManagerAndAdmin_Returns403(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.GetAsync("/api/handovers/pending");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Personalen på fartyget får 403, även när en överlämning väntar på fartygets skiftledare.
    [Fact]
    public async Task GetPending_StaffOnTheShip_Returns403()
    {
        await _world.HandOverAsync(_factory, "Inte för personalen.");
        var staff = await _factory.CreateClientForAsync(_world.StaffNumber);

        var response = await staff.GetAsync("/api/handovers/pending");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Utan token går det inte att se några överlämningar (401).
    [Fact]
    public async Task GetPending_WithoutToken_Returns401()
    {
        var response = await _factory.CreateClient().GetAsync("/api/handovers/pending");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Hjälpmetod: hämtar listan över väntande överlämningar som ett av kontona.
    private async Task<List<JsonElement>> GetPendingAsync(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);
        var list = await client.GetFromJsonAsync<JsonElement>("/api/handovers/pending");
        return list.EnumerateArray().ToList();
    }
}
