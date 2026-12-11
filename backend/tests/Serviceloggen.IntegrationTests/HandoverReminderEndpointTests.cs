using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// Testar påminnelsen om en okvitterad överlämning genom hela API:t, med en riktig databas (US-2.3):
// "Givet en överlämning som inte är kvitterad efter 30 minuter, när jag är inloggad, så ser jag en påminnelse."
// API:t säger det med fältet isOverdue på varje överlämning. Appen visar påminnelsen när fältet är sant.
//
// Varje test skapar en egen värld (se HandoverWorld) och lämnar över genom API:t. API:t sätter själv klockslaget
// till "nu", och ett test kan inte vänta en halvtimme. Därför flyttar testet klockslaget bakåt i databasen efteråt.
[Collection(ApiCollection.Name)]
public class HandoverReminderEndpointTests
{
    private readonly ApiFactory _factory;

    public HandoverReminderEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Hjälpmetod: ändrar när en överlämning gjordes, direkt i databasen.
    // HandedOverAt går inte att sätta utifrån (private set), så värdet ändras genom EF:s egen väg in till entiteten.
    private async Task MoveHandoverBackAsync(int handoverId, TimeSpan age)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var handover = await db.Handovers.FindAsync(handoverId);
        Assert.NotNull(handover);
        db.Entry(handover).Property(entity => entity.HandedOverAt).CurrentValue = DateTime.UtcNow - age;
        await db.SaveChangesAsync();
    }

    // Hjälpmetod: hämtar en lista med överlämningar och plockar ut den med rätt id.
    private static async Task<JsonElement> GetHandoverAsync(HttpClient client, string path, int handoverId)
    {
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var handovers = await response.Content.ReadFromJsonAsync<JsonElement>();
        return handovers.EnumerateArray().Single(handover => handover.GetProperty("id").GetInt32() == handoverId);
    }

    // En överlämning som just har gjorts är inte försenad. Mottagaren ser den, men utan påminnelse.
    [Fact]
    public async Task NewHandover_IsNotOverdue()
    {
        var world = await HandoverWorld.CreateAsync(_factory);
        var handoverId = await world.HandOverAsync(_factory, "Nyss överlämnat.");
        var receiver = await _factory.CreateClientForAsync(world.NextLeaderNumber);

        var handover = await GetHandoverAsync(receiver, "/api/handovers/pending", handoverId);

        Assert.False(handover.GetProperty("isOverdue").GetBoolean());
    }

    // Kriteriet: efter mer än 30 minuter utan kvittering är överlämningen försenad för mottagaren.
    // Strax under gränsen är den det inte.
    [Theory]
    [InlineData(29, false)]
    [InlineData(31, true)]
    [InlineData(180, true)]
    public async Task UnacknowledgedHandover_IsOverdueForTheReceiverAfterThirtyMinutes(int minutesOld, bool expected)
    {
        var world = await HandoverWorld.CreateAsync(_factory);
        var handoverId = await world.HandOverAsync(_factory, "Väntar på kvittering.");
        await MoveHandoverBackAsync(handoverId, TimeSpan.FromMinutes(minutesOld));
        var receiver = await _factory.CreateClientForAsync(world.NextLeaderNumber);

        var handover = await GetHandoverAsync(receiver, "/api/handovers/pending", handoverId);

        Assert.Equal(expected, handover.GetProperty("isOverdue").GetBoolean());
    }

    // Den som lämnade över ser samma sak på sin egen lista.
    [Fact]
    public async Task UnacknowledgedOldHandover_IsOverdueForTheSenderToo()
    {
        var world = await HandoverWorld.CreateAsync(_factory);
        var handoverId = await world.HandOverAsync(_factory, "Väntar på kvittering.");
        await MoveHandoverBackAsync(handoverId, TimeSpan.FromMinutes(45));
        var sender = await _factory.CreateClientForAsync(world.LeaderNumber);

        var handover = await GetHandoverAsync(sender, "/api/handovers/sent", handoverId);

        Assert.True(handover.GetProperty("isOverdue").GetBoolean());
    }

    // När mottagaren kvitterar försvinner påminnelsen: överlämningen väntar inte längre på någon,
    // och för den som lämnade över är den inte längre försenad, fast kvitteringen kom sent.
    [Fact]
    public async Task AfterAcknowledging_TheReminderIsGone()
    {
        var world = await HandoverWorld.CreateAsync(_factory);
        var handoverId = await world.HandOverAsync(_factory, "Kvitteras sent.");
        await MoveHandoverBackAsync(handoverId, TimeSpan.FromMinutes(90));
        var receiver = await _factory.CreateClientForAsync(world.NextLeaderNumber);
        var sender = await _factory.CreateClientForAsync(world.LeaderNumber);

        var acknowledged = await receiver.PostAsync($"/api/handovers/{handoverId}/acknowledge", null);
        Assert.Equal(HttpStatusCode.NoContent, acknowledged.StatusCode);

        var pending = await receiver.GetFromJsonAsync<JsonElement>("/api/handovers/pending");
        Assert.DoesNotContain(pending.EnumerateArray(), handover => handover.GetProperty("id").GetInt32() == handoverId);

        var sent = await GetHandoverAsync(sender, "/api/handovers/sent", handoverId);
        Assert.False(sent.GetProperty("isOverdue").GetBoolean());
    }

    // Påminnelsen gäller bara mottagaren. En tredje skiftledare på samma fartyg, som inte har nästa skift,
    // får ingen försenad överlämning i sin lista.
    [Fact]
    public async Task OverdueHandover_IsNotShownToAShiftLeaderItIsNotAddressedTo()
    {
        var world = await HandoverWorld.CreateAsync(_factory);
        var handoverId = await world.HandOverAsync(_factory, "Inte till den tredje.");
        await MoveHandoverBackAsync(handoverId, TimeSpan.FromMinutes(45));
        var other = await _factory.CreateClientForAsync(world.OtherLeaderNumber);

        var pending = await other.GetFromJsonAsync<JsonElement>("/api/handovers/pending");

        Assert.DoesNotContain(pending.EnumerateArray(), handover => handover.GetProperty("id").GetInt32() == handoverId);
    }
}
