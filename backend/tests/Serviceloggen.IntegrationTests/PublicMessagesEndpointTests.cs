using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Api.Security;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;
// Route finns både i vår domän och i ASP.NET. Raden talar om att det är vår som menas i den här filen.
using Route = Serviceloggen.Domain.Entities.Route;

namespace Serviceloggen.IntegrationTests;

// Testar GET /api/public/departures/{publicCode}/messages, passagerarsidans enda anrop (US-4.2),
// och missbruksberättelsen MB-4: en utomstående som gissar adresser och koder.
//
// Klassen har en egen rutt, "Testrutt Publik", med två fartyg och en avgång var.
// Meddelandena läggs in direkt i databasen, så att de kan få bestämda tider:
// - Första fartygets avgång: två aktiva meddelanden, ett som har gått ut och ett som är borttaget.
// - Andra fartygets avgång: ett aktivt meddelande. Det ska aldrig synas på den första avgångens sida.
// - En tredje avgång har inga meddelanden alls.
[Collection(ApiCollection.Name)]
public class PublicMessagesEndpointTests : IAsyncLifetime
{
    private const string TestRouteName = "Testrutt Publik";
    private const string SenderNumber = "8701";
    private const string SenderName = "Hemlig Avsändare";

    private readonly ApiFactory _factory;

    // De tre avgångarnas publika koder. Sätts i InitializeAsync.
    private string _code = "";
    private string _neighbourCode = "";
    private string _emptyCode = "";

    public PublicMessagesEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Skapar klassens egen rutt, fartyg, avgångar och meddelanden om de inte redan finns.
    public async Task InitializeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var sender = await db.Users.SingleOrDefaultAsync(user => user.EmployeeNumber == SenderNumber);
        if (sender is null)
        {
            var route = new Route(TestRouteName);
            db.Routes.Add(route);
            await db.SaveChangesAsync();

            var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testpublik");
            var neighbour = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testpublik Granne");
            var third = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testpublik Tom");
            db.Workplaces.AddRange(ship, neighbour, third);
            await db.SaveChangesAsync();

            var now = DateTime.UtcNow;
            var departure = new Departure(route.Id, ship.Id, now.AddHours(-4), now.AddHours(6), Departure.NewPublicCode());
            var neighbourDeparture = new Departure(route.Id, neighbour.Id, now.AddHours(-4), now.AddHours(6), Departure.NewPublicCode());
            var emptyDeparture = new Departure(route.Id, third.Id, now.AddHours(-4), now.AddHours(6), Departure.NewPublicCode());
            db.Departures.AddRange(departure, neighbourDeparture, emptyDeparture);

            var passwordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(ApiFactory.TestPassword);
            sender = new User(SenderNumber, SenderName, UserRole.ShiftLeader, ship.Id, passwordHash);
            db.Users.Add(sender);
            await db.SaveChangesAsync();

            var removed = new PassengerMessage(departure.Id, sender.Id, "Borttaget meddelande.", now.AddMinutes(-20), now.AddHours(2));
            db.PassengerMessages.AddRange(
                new PassengerMessage(departure.Id, sender.Id, "Butiken på däck 7 är stängd.", now.AddMinutes(-90), now.AddHours(2)),
                new PassengerMessage(departure.Id, sender.Id, "Restaurangen stänger 21:00 ikväll.", now.AddMinutes(-30), now.AddHours(2)),
                new PassengerMessage(departure.Id, sender.Id, "Utgånget meddelande.", now.AddHours(-3), now.AddHours(-2)),
                removed,
                new PassengerMessage(neighbourDeparture.Id, sender.Id, "Grannfartygets meddelande.", now.AddMinutes(-10), now.AddHours(2)));

            // Det finns ännu ingen metod för att ta bort ett meddelande (den kommer med US-4.3).
            // Här sätts fältet direkt, så att testet redan nu visar att ett borttaget meddelande inte lämnas ut.
            db.Entry(removed).Property(message => message.Removed).CurrentValue = true;
            await db.SaveChangesAsync();
        }

        var shipId = sender.WorkplaceId!.Value;
        var routeId = await db.Workplaces.Where(workplace => workplace.Id == shipId).Select(workplace => workplace.RouteId).SingleAsync();
        var departures = await (
            from departure in db.Departures
            join workplace in db.Workplaces on departure.ShipId equals workplace.Id
            where departure.RouteId == routeId
            select new { workplace.Name, departure.PublicCode }).ToListAsync();

        _code = departures.Single(departure => departure.Name == "M/S Testpublik").PublicCode;
        _neighbourCode = departures.Single(departure => departure.Name == "M/S Testpublik Granne").PublicCode;
        _emptyCode = departures.Single(departure => departure.Name == "M/S Testpublik Tom").PublicCode;
    }

    // Inget att städa: databasen kastas när alla tester är klara.
    public Task DisposeAsync() => Task.CompletedTask;

    private static string PathFor(string code) => $"/api/public/departures/{code}/messages";

    // ---- US-4.2 ----

    // Första och andra kriteriet: utan inloggning visas de aktiva meddelandena, nyast först.
    // Det som har gått ut och det som är borttaget finns inte med.
    [Fact]
    public async Task GetMessages_WithoutLogin_ReturnsActiveMessagesNewestFirst()
    {
        var anonymous = _factory.CreateClient();

        var response = await anonymous.GetAsync(PathFor(_code));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(TestRouteName, body.GetProperty("routeName").GetString());
        var texts = body.GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("text").GetString()).ToList();
        Assert.Equal(["Restaurangen stänger 21:00 ikväll.", "Butiken på däck 7 är stängd."], texts);
    }

    // Tredje kriteriet: en avgång utan meddelanden svarar 200 med en tom lista. Sidan visar då "inget nytt".
    [Fact]
    public async Task GetMessages_DepartureWithoutMessages_ReturnsAnEmptyList()
    {
        var response = await _factory.CreateClient().GetAsync(PathFor(_emptyCode));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, body.GetProperty("messages").GetArrayLength());
    }

    // Varje kod visar bara sin egen avgångs meddelanden.
    [Fact]
    public async Task GetMessages_ShowsOnlyTheDeparturesOwnMessages()
    {
        var body = await _factory.CreateClient().GetFromJsonAsync<JsonElement>(PathFor(_neighbourCode));

        var texts = body.GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("text").GetString()).ToList();
        Assert.Equal(["Grannfartygets meddelande."], texts);
    }

    // ---- MB-4 ----

    // Andra punkten: svaret innehåller bara text och tid (och rutten och avgångstiden, beslut 73).
    // Testet läser av exakt vilka fält som finns i svaret, och letar efter avsändarens namn i hela texten.
    [Fact]
    public async Task GetMessages_ResponseContainsOnlyTextAndTime()
    {
        var response = await _factory.CreateClient().GetAsync(PathFor(_code));
        var raw = await response.Content.ReadAsStringAsync();
        var body = JsonSerializer.Deserialize<JsonElement>(raw);

        Assert.Equal(["departsAt", "messages", "routeName"], body.EnumerateObject().Select(property => property.Name).Order());
        Assert.All(body.GetProperty("messages").EnumerateArray(), message =>
            Assert.Equal(["sentAt", "text"], message.EnumerateObject().Select(property => property.Name).Order()));

        Assert.DoesNotContain("Hemlig", raw);
        Assert.DoesNotContain(SenderNumber, raw);
        Assert.DoesNotContain("M/S", raw);
    }

    // Tredje punkten: en kod som inte finns ger bara "Avgången hittades inte". Värden som inte ens ser ut som
    // en kod ger exakt samma svar, också stora bokstäver och en avgångs id-nummer.
    [Theory]
    [InlineData("zzzz9999")]
    [InlineData("1")]
    [InlineData("ABCD2345")]
    [InlineData("abcd2345x")]
    [InlineData("%27%20OR%201%3D1")]
    public async Task GetMessages_UnknownCode_Returns404DepartureNotFound(string code)
    {
        var response = await _factory.CreateClient().GetAsync(PathFor(code));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Avgången hittades inte", problem.GetProperty("title").GetString());
        Assert.Equal("Kontrollera att länken är rätt.", problem.GetProperty("detail").GetString());
        Assert.False(problem.TryGetProperty("messages", out _));
    }

    // En riktig kod med stora bokstäver ger inte heller någon träff.
    [Fact]
    public async Task GetMessages_RealCodeInUpperCase_Returns404()
    {
        var response = await _factory.CreateClient().GetAsync(PathFor(_code.ToUpperInvariant()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // Första punkten: utan inloggning nekas varje endpoint utom /api/public/... med 401.
    // Testet frågar API:t självt vilka endpoints som finns och anropar var och en utan token.
    // En ny endpoint som någon glömmer att skydda gör alltså testet rött, utan att testet behöver ändras.
    // Undantagen är de tre som ska vara öppna: passagerarsidan, inloggningen och hälsokontrollen.
    [Fact]
    public async Task EveryEndpointExceptThePublicOnes_Returns401WithoutLogin()
    {
        var anonymous = _factory.CreateClient();
        var endpoints = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        var checkedCount = 0;

        foreach (var endpoint in endpoints)
        {
            var pattern = endpoint.RoutePattern.RawText ?? "";
            if (pattern.StartsWith("api/public/") || pattern == "api/auth/login" || pattern == "api/health")
            {
                continue;
            }

            // Platshållare som {id:int} byts mot 1, så att adressen går att anropa.
            var path = "/" + Regex.Replace(pattern, @"\{[^}]+\}", "1");
            var method = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single();

            var response = await anonymous.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{method} {path} svarade {(int)response.StatusCode} utan inloggning.");
            checkedCount++;
        }

        // Skydd mot att testet blir grönt för att listan råkade vara tom.
        Assert.True(checkedCount >= 15, $"Bara {checkedCount} endpoints kontrollerades.");
    }

    // ---- Taket per avsändare (beslut 74) ----

    // Anropet efter taket får 429 med ett svar på svenska. En annan avsändare påverkas inte.
    // Testet startar en egen kopia av API:t med nyckeln påslagen och taket sänkt till tre anrop per minut.
    [Fact]
    public async Task RequestOverTheLimit_Returns429ForThatSenderOnly()
    {
        const string key = "en-pahittad-nyckel-bara-for-tester";
        await using var api = _factory.WithWebHostBuilder(builder => builder
            .UseSetting("Proxy:Key", key)
            .UseSetting("PublicRateLimit:RequestsPerMinute", "3"));

        // Klienterna ser ut som vår nginx: de skickar nyckeln och besökarens adress.
        // Adresserna är ur 203.0.113.x, en serie som är reserverad för exempel.
        HttpClient ClientFrom(string address)
        {
            var client = api.CreateClient();
            client.DefaultRequestHeaders.Add(ProxyKeyMiddleware.HeaderName, key);
            client.DefaultRequestHeaders.Add(LoginRateLimit.ClientAddressHeader, address);
            return client;
        }

        var guesser = ClientFrom("203.0.113.40");
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await guesser.GetAsync(PathFor("zzzz9999"))).StatusCode);
        }

        var overTheLimit = await guesser.GetAsync(PathFor(_code));
        var problem = await overTheLimit.Content.ReadFromJsonAsync<JsonElement>();
        var passenger = await ClientFrom("203.0.113.41").GetAsync(PathFor(_code));

        Assert.Equal(HttpStatusCode.TooManyRequests, overTheLimit.StatusCode);
        Assert.Equal("För många anrop", problem.GetProperty("title").GetString());
        Assert.False(problem.TryGetProperty("messages", out _));
        Assert.Equal(HttpStatusCode.OK, passenger.StatusCode);
    }
}
