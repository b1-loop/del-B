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

// Testar POST /api/departures/{id}/messages genom hela kedjan: token, controller, PassengerMessageService,
// entiteten och databasen (US-4.1 och missbruksberättelsen MB-5).
//
// Klassen har en egen rutt, "Testrutt Meddelande", med två fartyg:
// - "M/S Testmeddelande" har en avgång som pågår och en som slutade i går.
//   Konton: 8601 (skiftledare) och 8602 (personal).
// - "M/S Testmeddelande Granne" har en egen pågående avgång. Konto: 8603 (skiftledare).
// Seed-datans fartyg används inte, eftersom det ligger i hamn vissa tider på dygnet.
[Collection(ApiCollection.Name)]
public class SendPassengerMessageEndpointTests : IAsyncLifetime
{
    private const string TestRouteName = "Testrutt Meddelande";
    private const string LeaderNumber = "8601";
    private const string StaffNumber = "8602";
    private const string NeighbourLeaderNumber = "8603";

    private readonly ApiFactory _factory;

    // Id-nummer som testerna behöver. Sätts i InitializeAsync.
    private int _ongoingDepartureId;
    private int _endedDepartureId;
    private int _neighbourDepartureId;
    private string _ongoingPublicCode = "";
    private int _shipId;

    public SendPassengerMessageEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar klassens egen rutt, fartyg, avgångar och konton om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var leader = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == LeaderNumber);
        if (leader is null)
        {
            var route = new Route(TestRouteName);
            db.Routes.Add(route);
            await db.SaveChangesAsync();

            var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testmeddelande");
            var neighbour = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testmeddelande Granne");
            db.Workplaces.AddRange(ship, neighbour);
            await db.SaveChangesAsync();

            // Avgångarna som pågår gick för en timme sedan och kommer fram om sex timmar.
            // Testdatabasen lever bara medan testerna körs, så de pågår säkert under hela körningen.
            var now = DateTime.UtcNow;
            db.Departures.AddRange(
                new Departure(route.Id, ship.Id, now.AddHours(-1), now.AddHours(6), Departure.NewPublicCode()),
                new Departure(route.Id, ship.Id, now.AddHours(-30), now.AddHours(-20), Departure.NewPublicCode()),
                new Departure(route.Id, neighbour.Id, now.AddHours(-1), now.AddHours(6), Departure.NewPublicCode()));

            var passwordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(ApiFactory.TestPassword);
            leader = new User(LeaderNumber, "Testmeddelande Skiftledare", UserRole.ShiftLeader, ship.Id, passwordHash);
            db.Users.AddRange(
                leader,
                new User(StaffNumber, "Testmeddelande Personal", UserRole.Staff, ship.Id, passwordHash),
                new User(NeighbourLeaderNumber, "Testmeddelande Granne", UserRole.ShiftLeader, neighbour.Id, passwordHash));
            await db.SaveChangesAsync();
        }

        var shipId = leader.WorkplaceId!.Value;
        _shipId = shipId;
        var utcNow = DateTime.UtcNow;
        var ongoing = await db.Departures.SingleAsync(departure => departure.ShipId == shipId && departure.ArrivesAt > utcNow);
        _ongoingDepartureId = ongoing.Id;
        _ongoingPublicCode = ongoing.PublicCode;
        _endedDepartureId = await db.Departures.Where(departure => departure.ShipId == shipId && departure.ArrivesAt < utcNow).Select(departure => departure.Id).SingleAsync();
        _neighbourDepartureId = await db.Departures.Where(departure => departure.ShipId != shipId && departure.RouteId == ongoing.RouteId).Select(departure => departure.Id).SingleAsync();
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // Hjälpmetod: hämtar meddelandena som är sparade för en avgång, direkt ur databasen.
    private async Task<List<PassengerMessage>> SavedMessagesAsync(int departureId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.PassengerMessages.Where(message => message.DepartureId == departureId).OrderBy(message => message.Id).ToListAsync();
    }

    private static object Message(string text, string visibleFor = "OneHour") => new { text, visibleFor };

    // ---- US-4.1, första kriteriet ----

    // Skiftledaren på ett fartyg med en pågående avgång skickar ett meddelande, och det sparas på avgången.
    // Att det också visas på den publika sidan bevisas i testerna för US-4.2.
    [Fact]
    public async Task Send_ShiftLeaderOnOngoingDeparture_Returns201AndSavesTheMessage()
    {
        var leader = await _factory.CreateClientForAsync(LeaderNumber);
        var before = DateTime.UtcNow;

        var response = await leader.PostAsJsonAsync($"/api/departures/{_ongoingDepartureId}/messages", Message("Restaurangen stänger 21:00 ikväll."));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(_ongoingPublicCode, body.GetProperty("publicCode").GetString());

        // Tiden sätts av servern: en timme från nu, med några sekunders marginal för testets egen körtid.
        var visibleUntil = body.GetProperty("visibleUntil").GetDateTime().ToUniversalTime();
        Assert.InRange(visibleUntil, before.AddHours(1).AddSeconds(-5), DateTime.UtcNow.AddHours(1).AddSeconds(5));

        var saved = (await SavedMessagesAsync(_ongoingDepartureId)).Single(message => message.Id == body.GetProperty("id").GetInt32());
        Assert.Equal("Restaurangen stänger 21:00 ikväll.", saved.Text);
        Assert.False(saved.Removed);
        Assert.InRange(saved.CreatedAt, before.AddSeconds(-5), DateTime.UtcNow.AddSeconds(5));
    }

    // Vem som skickade kommer från token. Fält i anropet som försöker bestämma avsändare, avgång,
    // tid eller status ignoreras.
    [Fact]
    public async Task Send_ExtraFieldsInTheBody_AreIgnored()
    {
        var leader = await _factory.CreateClientForAsync(LeaderNumber);

        var response = await leader.PostAsJsonAsync($"/api/departures/{_ongoingDepartureId}/messages", new
        {
            text = "Med extra fält.",
            visibleFor = "ThirtyMinutes",
            createdById = 1,
            departureId = _neighbourDepartureId,
            visibleUntil = DateTime.UtcNow.AddYears(5),
            removed = true
        });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = (await SavedMessagesAsync(_ongoingDepartureId)).Single(message => message.Id == body.GetProperty("id").GetInt32());
        Assert.Equal(_ongoingDepartureId, saved.DepartureId);
        Assert.NotEqual(1, saved.CreatedById);
        Assert.False(saved.Removed);
        Assert.True(saved.VisibleUntil < DateTime.UtcNow.AddHours(1));
        Assert.Empty(await SavedMessagesAsync(_neighbourDepartureId));
    }

    // Exakt 200 tecken går bra (KF-8).
    [Fact]
    public async Task Send_ExactlyTwoHundredCharacters_Returns201()
    {
        var leader = await _factory.CreateClientForAsync(LeaderNumber);

        var response = await leader.PostAsJsonAsync($"/api/departures/{_ongoingDepartureId}/messages", Message(new string('b', 200)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // Arbetsplatsens översikt lämnar ut den pågående avgångens publika kod,
    // så att appen kan länka till passagerarsidan ("Se som passagerare" i wireframe V7).
    [Fact]
    public async Task GetWorkplace_ShipWithOngoingDeparture_IncludesThePublicCode()
    {
        var leader = await _factory.CreateClientForAsync(LeaderNumber);

        var overview = await leader.GetFromJsonAsync<JsonElement>($"/api/workplaces/{_shipId}");

        Assert.Equal(_ongoingPublicCode, overview.GetProperty("ongoingDeparture").GetProperty("publicCode").GetString());
    }

    // ---- US-4.1, andra kriteriet, och MB-5: tomt eller för långt sparas inte, och svaret säger varför ----

    [Theory]
    [InlineData("", "Skriv ett meddelande.")]
    [InlineData("    ", "Skriv ett meddelande.")]
    public async Task Send_EmptyText_Returns400WithTheReasonAndSavesNothing(string text, string expectedDetail)
    {
        var leader = await _factory.CreateClientForAsync(LeaderNumber);
        var before = (await SavedMessagesAsync(_ongoingDepartureId)).Count;

        var response = await leader.PostAsJsonAsync($"/api/departures/{_ongoingDepartureId}/messages", Message(text));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(expectedDetail, problem.GetProperty("detail").GetString());
        Assert.Equal(before, (await SavedMessagesAsync(_ongoingDepartureId)).Count);
    }

    // MB-5, tredje punkten: fler än 200 tecken, skickat direkt till API:t, nekas med 400.
    [Fact]
    public async Task Send_TwoHundredAndOneCharacters_Returns400AndSavesNothing()
    {
        var leader = await _factory.CreateClientForAsync(LeaderNumber);
        var before = (await SavedMessagesAsync(_ongoingDepartureId)).Count;

        var response = await leader.PostAsJsonAsync($"/api/departures/{_ongoingDepartureId}/messages", Message(new string('c', 201)));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Meddelandet får vara högst 200 tecken.", problem.GetProperty("detail").GetString());
        Assert.Equal(before, (await SavedMessagesAsync(_ongoingDepartureId)).Count);
    }

    // Tidsvalet måste finnas och vara ett av de fyra. Ett påhittat val går inte att läsa, och ett tal utanför listan nekas.
    [Fact]
    public async Task Send_WithoutOrWithUnknownDuration_Returns400()
    {
        var leader = await _factory.CreateClientForAsync(LeaderNumber);
        var path = $"/api/departures/{_ongoingDepartureId}/messages";

        var missing = await leader.PostAsJsonAsync(path, new { text = "Utan tidsval." });
        var madeUp = await leader.PostAsJsonAsync(path, new { text = "Påhittat tidsval.", visibleFor = "Forever" });
        var outOfRange = await leader.PostAsJsonAsync(path, new { text = "Tal utanför listan.", visibleFor = 99 });

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("Välj hur länge meddelandet ska visas.", (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, madeUp.StatusCode);
        Assert.Equal("Anropet gick inte att läsa", (await madeUp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, outOfRange.StatusCode);
    }

    // ---- MB-5: fel person ----

    // MB-5, första punkten: inloggad som Personal nekas anropet med 403 (KF-1), och inget sparas.
    [Fact]
    public async Task Send_AsStaff_Returns403AndSavesNothing()
    {
        var staff = await _factory.CreateClientForAsync(StaffNumber);
        var before = (await SavedMessagesAsync(_ongoingDepartureId)).Count;

        var response = await staff.PostAsJsonAsync($"/api/departures/{_ongoingDepartureId}/messages", Message("Från personalen."));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("Bara skiftledare får skicka meddelanden till passagerarna.", problem.GetProperty("detail").GetString());
        Assert.Equal(before, (await SavedMessagesAsync(_ongoingDepartureId)).Count);
    }

    // Ruttansvarig och admin får inte heller skicka (behörighetsmatrisen). Kontona kommer från seed-datan.
    [Theory]
    [InlineData("3001")]
    [InlineData("9001")]
    public async Task Send_AsRouteManagerOrAdmin_Returns403(string employeeNumber)
    {
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.PostAsJsonAsync($"/api/departures/{_ongoingDepartureId}/messages", Message("Från fel roll."));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // En skiftledare får bara skicka på sitt eget fartygs avgång. Grannfartygets avgång och en avgång
    // som inte finns ger exakt samma svar, så att svaret inte avslöjar vilka avgångar som finns.
    [Fact]
    public async Task Send_ToAnotherShipsDepartureOrOneThatDoesNotExist_ReturnsTheSame403()
    {
        var neighbourLeader = await _factory.CreateClientForAsync(NeighbourLeaderNumber);

        var anotherShips = await neighbourLeader.PostAsJsonAsync($"/api/departures/{_ongoingDepartureId}/messages", Message("Till fel fartyg."));
        var missing = await neighbourLeader.PostAsJsonAsync("/api/departures/999999/messages", Message("Till ingen."));

        Assert.Equal(HttpStatusCode.Forbidden, anotherShips.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        var first = (await anotherShips.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        var second = (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        Assert.Equal(first, second);
        Assert.DoesNotContain(await SavedMessagesAsync(_ongoingDepartureId), message => message.Text == "Till fel fartyg.");
    }

    // Utan token kommer anropet inte fram alls.
    [Fact]
    public async Task Send_WithoutToken_Returns401()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync($"/api/departures/{_ongoingDepartureId}/messages", Message("Utan inloggning."));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- Avgången måste pågå ----

    [Fact]
    public async Task Send_ToADepartureThatHasEnded_Returns400AndSavesNothing()
    {
        var leader = await _factory.CreateClientForAsync(LeaderNumber);

        var response = await leader.PostAsJsonAsync($"/api/departures/{_endedDepartureId}/messages", Message("För sent."));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.StartsWith("Avgången pågår inte just nu.", problem.GetProperty("detail").GetString());
        Assert.Empty(await SavedMessagesAsync(_endedDepartureId));
    }

    // ---- MB-5, andra punkten: kod i meddelandet ----

    // Text med <script> sparas ordagrant, som text, och lämnas tillbaka som JSON och inte som HTML.
    // Att den visas som vanlig text på den publika sidan och aldrig körs bevisas i testerna för US-4.2.
    [Fact]
    public async Task Send_TextWithScriptTag_IsStoredAsPlainText()
    {
        var leader = await _factory.CreateClientForAsync(LeaderNumber);
        const string text = "<script>alert(1)</script><img src=x onerror=alert(1)>";

        var response = await leader.PostAsJsonAsync($"/api/departures/{_ongoingDepartureId}/messages", Message(text));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var saved = (await SavedMessagesAsync(_ongoingDepartureId)).Single(message => message.Id == body.GetProperty("id").GetInt32());
        Assert.Equal(text, saved.Text);
    }
}
