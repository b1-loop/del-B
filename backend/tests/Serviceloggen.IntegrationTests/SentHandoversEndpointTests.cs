using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// Testar GET /api/handovers/sent genom hela kedjan. Testerna bevisar US-2.2, andra kriteriet:
// den som lämnade över ser namnet och tiden för kvitteringen. De bevisar också att ingen annan
// ser överlämningen här.
// Varje test får en egen värld med fartyg, konton och skift (se HandoverWorld).
[Collection(ApiCollection.Name)]
public class SentHandoversEndpointTests : IAsyncLifetime
{
    private readonly ApiFactory _factory;

    // Testets värld. Sätts i InitializeAsync.
    private HandoverWorld _world = null!;

    public SentHandoversEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        _world = await HandoverWorld.CreateAsync(_factory);
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // Innan någon har kvitterat ser avsändaren sin överlämning med kommentar och problem, utan kvittering.
    [Fact]
    public async Task GetSent_BeforeAnyoneHasAcknowledged_SenderSeesTheHandoverAsNotAcknowledged()
    {
        var issueId = await _world.LogIssueAsync(_factory, "Skickad hytt 1");
        var handoverId = await _world.HandOverAsync(_factory, "Tekniker kommer 06:00.");

        var handover = Assert.Single(await GetSentAsync(_world.LeaderNumber));

        Assert.Equal(handoverId, handover.GetProperty("id").GetInt32());
        Assert.Equal("Tekniker kommer 06:00.", handover.GetProperty("comment").GetString());
        Assert.Equal(HandoverWorld.LeaderName, handover.GetProperty("handedOverByName").GetString());
        Assert.Equal(JsonValueKind.Null, handover.GetProperty("acknowledgedByName").ValueKind);
        Assert.Equal(JsonValueKind.Null, handover.GetProperty("acknowledgedAt").ValueKind);
        Assert.Equal(issueId, Assert.Single(handover.GetProperty("issues").EnumerateArray()).GetProperty("id").GetInt32());
    }

    // US-2.2, andra kriteriet: överlämningen är kvitterad. När den som lämnade över tittar
    // ser hen namnet på den som kvitterade och tiden.
    [Fact]
    public async Task GetSent_AfterTheReceiverHasAcknowledged_SenderSeesNameAndTime()
    {
        var handoverId = await _world.HandOverAsync(_factory, "Ska kvitteras.");
        var receiver = await _factory.CreateClientForAsync(_world.NextLeaderNumber);
        var before = DateTime.UtcNow;
        var acknowledging = await receiver.PostAsync($"/api/handovers/{handoverId}/acknowledge", null);
        Assert.Equal(HttpStatusCode.NoContent, acknowledging.StatusCode);

        var handover = Assert.Single(await GetSentAsync(_world.LeaderNumber));

        Assert.Equal(HandoverWorld.NextLeaderName, handover.GetProperty("acknowledgedByName").GetString());
        Assert.InRange(handover.GetProperty("acknowledgedAt").GetDateTime(), before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
    }

    // Listan visar bara det man själv har lämnat över. Mottagaren och en tredje skiftledare på samma fartyg
    // ser inte överlämningen här.
    [Fact]
    public async Task GetSent_ReceiverAndOtherLeaderOnTheShip_DoNotSeeSomeoneElsesHandover()
    {
        await _world.HandOverAsync(_factory, "Från skiftledaren.");

        Assert.Empty(await GetSentAsync(_world.NextLeaderNumber));
        Assert.Empty(await GetSentAsync(_world.OtherLeaderNumber));
    }

    // De senaste överlämningarna visas, nyast först och högst fem. Den äldsta av sex kommer inte med.
    [Fact]
    public async Task GetSent_SixHandovers_ReturnsTheFiveNewestNewestFirst()
    {
        // Ett skift lämnas över en gång, så sex överlämningar kräver sex skift. De läggs in direkt i databasen
        // som äldre skift med var sin överlämning. Den äldsta läggs in sist, så att testet visar att det är
        // tiden som avgör ordningen och inte id.
        var start = DateTime.UtcNow.Date.AddDays(-10);
        var comments = new[] { "Dag 2", "Dag 3", "Dag 4", "Dag 5", "Dag 6", "Dag 1" };
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var comment in comments)
            {
                var day = int.Parse(comment[4..]);
                var shift = new Shift(_world.ShipId, _world.LeaderId, start.AddDays(day), start.AddDays(day).AddHours(8));
                db.Shifts.Add(shift);
                await db.SaveChangesAsync();
                db.Handovers.Add(new Handover(shift.Id, toShiftId: null, _world.LeaderId, comment, start.AddDays(day).AddHours(7), []));
                await db.SaveChangesAsync();
            }
        }

        var sent = await GetSentAsync(_world.LeaderNumber);

        Assert.Equal(
            new[] { "Dag 6", "Dag 5", "Dag 4", "Dag 3", "Dag 2" },
            sent.Select(handover => handover.GetProperty("comment").GetString()));
    }

    // Den som inte har lämnat över något får 200 med en tom lista.
    [Fact]
    public async Task GetSent_NothingHandedOver_Returns200WithEmptyList()
    {
        var client = await _factory.CreateClientForAsync(_world.LeaderNumber);

        var response = await client.GetAsync("/api/handovers/sent");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync());
    }

    // Behörighetsmatrisen: den ruttansvariga och admin får 403.
    [Theory]
    [InlineData("3001")]
    [InlineData("9001")]
    public async Task GetSent_RouteManagerAndAdmin_Returns403(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.GetAsync("/api/handovers/sent");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Personalen på fartyget får 403, även när fartygets skiftledare har lämnat över.
    [Fact]
    public async Task GetSent_StaffOnTheShip_Returns403()
    {
        await _world.HandOverAsync(_factory, "Inte för personalen.");
        var staff = await _factory.CreateClientForAsync(_world.StaffNumber);

        var response = await staff.GetAsync("/api/handovers/sent");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Utan token går det inte att se några överlämningar (401).
    [Fact]
    public async Task GetSent_WithoutToken_Returns401()
    {
        var response = await _factory.CreateClient().GetAsync("/api/handovers/sent");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Hjälpmetod: hämtar listan över egna överlämningar som ett av kontona.
    private async Task<List<JsonElement>> GetSentAsync(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);
        var list = await client.GetFromJsonAsync<JsonElement>("/api/handovers/sent");
        return list.EnumerateArray().ToList();
    }
}
