using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;
// Route finns både i vår domän och i ASP.NET. Raden talar om att det är vår som menas i den här filen.
using Route = Serviceloggen.Domain.Entities.Route;

namespace Serviceloggen.IntegrationTests;

// Testar GET /api/departures/{id}/messages och DELETE /api/messages/{id} genom hela kedjan (US-4.3).
//
// Klassen har en egen rutt, "Testrutt Ta bort", med två fartyg som båda har en pågående avgång:
// - "M/S Testbort": konton 8801 och 8802 (två skiftledare) och 8803 (personal).
// - "M/S Testbort Granne": konto 8804 (skiftledare).
// Varje test skickar sina egna meddelanden genom API:t, med en text som bara det testet använder.
[Collection(ApiCollection.Name)]
public class RemovePassengerMessageEndpointTests : IAsyncLifetime
{
    private const string LeaderNumber = "8801";
    private const string SecondLeaderNumber = "8802";
    private const string StaffNumber = "8803";
    private const string NeighbourLeaderNumber = "8804";

    private readonly ApiFactory _factory;

    // Sätts i InitializeAsync.
    private int _departureId;
    private string _publicCode = "";

    public RemovePassengerMessageEndpointTests(ApiFactory factory)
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
            var route = new Route("Testrutt Ta bort");
            db.Routes.Add(route);
            await db.SaveChangesAsync();

            var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testbort");
            var neighbour = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testbort Granne");
            db.Workplaces.AddRange(ship, neighbour);
            await db.SaveChangesAsync();

            var now = DateTime.UtcNow;
            db.Departures.AddRange(
                new Departure(route.Id, ship.Id, now.AddHours(-1), now.AddHours(6), Departure.NewPublicCode()),
                new Departure(route.Id, neighbour.Id, now.AddHours(-1), now.AddHours(6), Departure.NewPublicCode()));

            var passwordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(ApiFactory.TestPassword);
            leader = new User(LeaderNumber, "Testbort Skiftledare", UserRole.ShiftLeader, ship.Id, passwordHash);
            db.Users.AddRange(
                leader,
                new User(SecondLeaderNumber, "Testbort Nästa Skift", UserRole.ShiftLeader, ship.Id, passwordHash),
                new User(StaffNumber, "Testbort Personal", UserRole.Staff, ship.Id, passwordHash),
                new User(NeighbourLeaderNumber, "Testbort Granne", UserRole.ShiftLeader, neighbour.Id, passwordHash));
            await db.SaveChangesAsync();
        }

        var shipId = leader.WorkplaceId!.Value;
        var departure = await db.Departures.SingleAsync(candidate => candidate.ShipId == shipId);
        _departureId = departure.Id;
        _publicCode = departure.PublicCode;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    // Hjälpmetod: skiftledaren 8801 skickar ett meddelande och får tillbaka dess id.
    private async Task<int> SendAsync(string text)
    {
        var leader = await _factory.CreateClientForAsync(LeaderNumber);
        var response = await leader.PostAsJsonAsync($"/api/departures/{_departureId}/messages", new { text, visibleFor = "OneHour" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    // Hjälpmetod: texterna som passagerarna ser just nu, hämtade utan inloggning från den publika sidan.
    private async Task<List<string?>> PublicTextsAsync()
    {
        var page = await _factory.CreateClient().GetFromJsonAsync<JsonElement>($"/api/public/departures/{_publicCode}/messages");

        return page.GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("text").GetString()).ToList();
    }

    // Hjälpmetod: läser raden direkt ur databasen. Null om den inte finns.
    private async Task<PassengerMessage?> RowAsync(int messageId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.PassengerMessages.AsNoTracking().SingleOrDefaultAsync(message => message.Id == messageId);
    }

    // ---- Kriteriet i US-4.3 ----

    // Givet ett publicerat meddelande på min avgång, när jag väljer "Ta bort", så försvinner det från den publika sidan.
    [Fact]
    public async Task Remove_ShiftLeaderOnOwnShip_Returns204AndMessageDisappearsFromThePublicPage()
    {
        var id = await SendAsync("Kriteriet: restaurangen stänger 21:00.");
        Assert.Contains("Kriteriet: restaurangen stänger 21:00.", await PublicTextsAsync());
        var leader = await _factory.CreateClientForAsync(LeaderNumber);

        var response = await leader.DeleteAsync($"/api/messages/{id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.DoesNotContain("Kriteriet: restaurangen stänger 21:00.", await PublicTextsAsync());

        // Raden finns kvar i databasen, märkt som borttagen, med texten orörd. Ingenting raderas.
        var row = await RowAsync(id);
        Assert.NotNull(row);
        Assert.True(row.Removed);
        Assert.Equal("Kriteriet: restaurangen stänger 21:00.", row.Text);
    }

    // Bara det valda meddelandet försvinner. Ett annat på samma avgång ligger kvar.
    [Fact]
    public async Task Remove_OnlyTheChosenMessageDisappears()
    {
        var wrong = await SendAsync("Bara ett: det här stämmer inte.");
        await SendAsync("Bara ett: det här stämmer.");
        var leader = await _factory.CreateClientForAsync(LeaderNumber);

        await leader.DeleteAsync($"/api/messages/{wrong}");

        var texts = await PublicTextsAsync();
        Assert.DoesNotContain("Bara ett: det här stämmer inte.", texts);
        Assert.Contains("Bara ett: det här stämmer.", texts);
    }

    // En annan skiftledare på samma fartyg, t.ex. nästa skift, får ta bort det som kollegan skickade.
    [Fact]
    public async Task Remove_AnotherShiftLeaderOnTheSameShip_Returns204()
    {
        var id = await SendAsync("Nästa skift tar bort det här.");
        var secondLeader = await _factory.CreateClientForAsync(SecondLeaderNumber);

        var response = await secondLeader.DeleteAsync($"/api/messages/{id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True((await RowAsync(id))!.Removed);
    }

    // Att ta bort samma meddelande en gång till ger samma svar. Två som trycker samtidigt får inget fel.
    [Fact]
    public async Task Remove_Twice_Returns204BothTimes()
    {
        var id = await SendAsync("Tas bort två gånger.");
        var leader = await _factory.CreateClientForAsync(LeaderNumber);

        var first = await leader.DeleteAsync($"/api/messages/{id}");
        var second = await leader.DeleteAsync($"/api/messages/{id}");

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
    }

    // ---- Det som ska nekas (behörighetsmatrisen, KF-1) ----

    // Personal på samma fartyg, ruttansvarig och admin får inte ta bort. Meddelandet syns kvar för passagerarna.
    [Theory]
    [InlineData(StaffNumber)]
    [InlineData("3001")]
    [InlineData("9001")]
    public async Task Remove_AnyRoleButShiftLeader_Returns403AndMessageStays(string employeeNumber)
    {
        var text = $"Fel roll {employeeNumber} försöker ta bort.";
        var id = await SendAsync(text);
        var client = await _factory.CreateClientForAsync(employeeNumber);

        var response = await client.DeleteAsync($"/api/messages/{id}");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("Bara skiftledare får se och ta bort meddelanden till passagerarna.", problem.GetProperty("detail").GetString());
        Assert.Contains(text, await PublicTextsAsync());
        Assert.False((await RowAsync(id))!.Removed);
    }

    // Grannfartygets skiftledare får inte ta bort, och får exakt samma svar som för ett meddelande som inte finns.
    [Fact]
    public async Task Remove_AnotherShipsMessageOrOneThatDoesNotExist_ReturnsTheSame403()
    {
        var id = await SendAsync("Grannen försöker ta bort.");
        var neighbourLeader = await _factory.CreateClientForAsync(NeighbourLeaderNumber);

        var anotherShips = await neighbourLeader.DeleteAsync($"/api/messages/{id}");
        var missing = await neighbourLeader.DeleteAsync("/api/messages/999999");

        Assert.Equal(HttpStatusCode.Forbidden, anotherShips.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        var first = (await anotherShips.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        var second = (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        Assert.Equal(first, second);
        Assert.Contains("Grannen försöker ta bort.", await PublicTextsAsync());
    }

    // Utan token kommer anropet inte fram, och meddelandet ligger kvar.
    [Fact]
    public async Task Remove_WithoutToken_Returns401AndMessageStays()
    {
        var id = await SendAsync("Utan inloggning.");

        var response = await _factory.CreateClient().DeleteAsync($"/api/messages/{id}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False((await RowAsync(id))!.Removed);
    }

    // ---- Listan som skiftledaren väljer ur (beslut 77) ----

    // Listan har de aktiva meddelandena med id, text, tid och sluttid, nyast först. Ett borttaget står inte kvar.
    [Fact]
    public async Task GetActive_ShiftLeader_ListsActiveMessagesAndNotRemovedOnes()
    {
        var removedId = await SendAsync("Listan: tas bort.");
        var keptId = await SendAsync("Listan: ligger kvar.");
        var leader = await _factory.CreateClientForAsync(LeaderNumber);
        await leader.DeleteAsync($"/api/messages/{removedId}");

        var response = await leader.GetAsync($"/api/departures/{_departureId}/messages");
        var list = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(list, item => item.GetProperty("id").GetInt32() == removedId);
        var kept = list.Single(item => item.GetProperty("id").GetInt32() == keptId);
        Assert.Equal("Listan: ligger kvar.", kept.GetProperty("text").GetString());
        Assert.Equal(["id", "sentAt", "text", "visibleUntil"], kept.EnumerateObject().Select(property => property.Name).Order());

        // Nyast först: id-numren delas ut i stigande ordning, så listan ska ha dem i fallande.
        var ids = list.Select(item => item.GetProperty("id").GetInt32()).ToList();
        Assert.Equal(ids.OrderByDescending(id => id), ids);
    }

    // Personal och grannfartygets skiftledare får inte se listan. Utan token svarar API:t 401.
    [Fact]
    public async Task GetActive_StaffNeighbourOrAnonymous_IsRefused()
    {
        var path = $"/api/departures/{_departureId}/messages";

        var staff = await (await _factory.CreateClientForAsync(StaffNumber)).GetAsync(path);
        var neighbour = await (await _factory.CreateClientForAsync(NeighbourLeaderNumber)).GetAsync(path);
        var anonymous = await _factory.CreateClient().GetAsync(path);

        Assert.Equal(HttpStatusCode.Forbidden, staff.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, neighbour.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    // ---- Inget raderas ----

    // API:t har en enda DELETE, och det är den här. Testet frågar API:t självt vilka endpoints som finns.
    // Lägger någon till en DELETE för t.ex. problem blir testet rött, och då får den personen läsa varför.
    [Fact]
    public void TheOnlyDeleteEndpointInTheApi_IsForPassengerMessages()
    {
        var deletes = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("DELETE") == true)
            .Select(endpoint => endpoint.RoutePattern.RawText)
            .ToList();

        Assert.Equal(["api/messages/{id:int}"], deletes);
    }
}
