using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests.Persistence;

// Testar IssueRepository mot en riktig databas med seed-datan.
// Sorteringen och filtreringen görs av PostgreSQL, så det är bara mot en riktig databas de går att bevisa.
// Databasen delas med andra testklasser som kan lägga till egna problem. Därför kontrollerar testerna
// egenskaper hos listan (t.ex. "ingen rad är stängd") i stället för ett exakt antal rader.
[Collection(ApiCollection.Name)]
public class IssueRepositoryTests
{
    private readonly ApiFactory _factory;

    public IssueRepositoryTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // US-1.4, första kriteriet: återkommande problem visas först.
    [Fact]
    public async Task GetOpenByWorkplace_Ship_PutsRecurringIssueBeforeOlderIssue()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var shipId = await GetWorkplaceIdAsync(scope, WorkplaceType.Ship);

        // När: fartygets öppna problem hämtas.
        var list = await issues.GetOpenByWorkplaceAsync(shipId);

        // Så: hytt 7312 är återkommande och kommer före butiksproblemet, fast butiksproblemet är äldre.
        var cabin = list.Single(item => item.Location == "Hytt 7312");
        var shop = list.Single(item => item.Location == "Butik däck 7");
        Assert.True(cabin.IsRecurring);
        Assert.True(shop.CreatedAt < cabin.CreatedAt);
        Assert.True(list.ToList().IndexOf(cabin) < list.ToList().IndexOf(shop));

        // Så: hela listan följer regeln. Hög svårighetsgrad står överst, inget återkommande problem kommer
        // efter ett som inte är det, och inom varje grupp står det äldsta först.
        var expectedOrder = list
            .OrderByDescending(item => item.Severity == IssueSeverity.High)
            .ThenByDescending(item => item.IsRecurring)
            .ThenBy(item => item.CreatedAt)
            .ThenBy(item => item.Id)
            .ToList();
        Assert.Equal(expectedOrder, list);
    }

    // US-1.4, andra kriteriet: Hög svårighetsgrad ligger överst (S8). Under dem kommer återkommande först, sedan äldst.
    // Testet har en egen arbetsplats med fem problem, så att ordningen går att kontrollera exakt.
    // Problemen sparas i en annan ordning än den väntade, så att id-numren inte råkar ge rätt svar.
    [Fact]
    public async Task GetOpenByWorkplace_MixedSeverities_PutsHighFirstThenRecurringThenOldest()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Givet: en egen rutt och ett eget fartyg, som inga andra tester loggar på.
        var route = new Route($"Testrutt Ordning {Guid.NewGuid():N}");
        db.Routes.Add(route);
        await db.SaveChangesAsync();
        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testordning");
        db.Workplaces.Add(ship);
        await db.SaveChangesAsync();

        var categoryId = await db.Categories.Select(category => category.Id).FirstAsync();
        var userId = await db.Users.Select(user => user.Id).FirstAsync();
        var now = DateTime.UtcNow;

        // Hjälpfunktion: ett problem med en nivå, en ålder i timmar och om det är återkommande.
        Issue Create(string location, IssueSeverity severity, int hoursAgo, bool recurring)
        {
            var issue = new Issue(ship.Id, departureId: null, categoryId, userId, location, "Testbeskrivning.", severity, now.AddHours(-hoursAgo));
            if (recurring)
            {
                issue.MarkAsRecurring();
            }

            return issue;
        }

        db.Issues.AddRange(
            Create("Låg, äldst av alla", IssueSeverity.Low, hoursAgo: 72, recurring: false),
            Create("Hög, nyast", IssueSeverity.High, hoursAgo: 1, recurring: false),
            Create("Medel, återkommande", IssueSeverity.Medium, hoursAgo: 48, recurring: true),
            Create("Hög, äldre", IssueSeverity.High, hoursAgo: 5, recurring: false),
            Create("Hög, återkommande", IssueSeverity.High, hoursAgo: 2, recurring: true));
        await db.SaveChangesAsync();

        // När: fartygets öppna problem hämtas.
        var list = await issues.GetOpenByWorkplaceAsync(ship.Id);

        // Så: de tre med Hög står först, fast det äldsta problemet har Låg. Bland dem går det återkommande först,
        // sedan det äldre. Därefter det återkommande med Medel, och sist det med Låg.
        Assert.Equal(
            new[] { "Hög, återkommande", "Hög, äldre", "Hög, nyast", "Medel, återkommande", "Låg, äldst av alla" },
            list.Select(item => item.Location));

        // Så: varje rad bär sin svårighetsgrad, så att listan kan visa den (US-1.4, första kriteriet).
        Assert.Equal(
            new[] { IssueSeverity.High, IssueSeverity.High, IssueSeverity.High, IssueSeverity.Medium, IssueSeverity.Low },
            list.Select(item => item.Severity));
    }

    // US-1.4, andra kriteriet, mot seed-datan: i terminalen har skylten svårighetsgraden Hög och handtorken Låg.
    // Skylten står först, fast handtorken loggades tidigare. Utan regeln hade det äldsta stått först.
    [Fact]
    public async Task GetOpenByWorkplace_Terminal_PutsHighSeverityBeforeOlderIssue()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var terminalId = await GetWorkplaceIdAsync(scope, WorkplaceType.Terminal);

        var list = (await issues.GetOpenByWorkplaceAsync(terminalId)).ToList();

        var sign = list.Single(item => item.Location == "Incheckning fil 3");
        var handDryer = list.Single(item => item.Location == "Vänthall plan 1");
        Assert.Equal(IssueSeverity.High, sign.Severity);
        Assert.Equal(IssueSeverity.Low, handDryer.Severity);
        Assert.True(handDryer.CreatedAt < sign.CreatedAt);
        Assert.True(list.IndexOf(sign) < list.IndexOf(handDryer));
    }

    // US-1.4: raden har det som kortet i startvyn visar, med namn i stället för id-nummer.
    [Fact]
    public async Task GetOpenByWorkplace_Ship_ReturnsNamesOfCategoryAndCreator()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var shipId = await GetWorkplaceIdAsync(scope, WorkplaceType.Ship);

        var list = await issues.GetOpenByWorkplaceAsync(shipId);

        // Så: kategorin och den som loggade kommer med som text, och tiden är i UTC.
        var cabin = list.Single(item => item.Location == "Hytt 7312");
        Assert.Equal("Hytt", cabin.CategoryName);
        Assert.Equal("Ida", cabin.CreatedByName);
        Assert.Equal(DateTimeKind.Utc, cabin.CreatedAt.Kind);
    }

    // US-1.8 och MB-7: en rättning sparas i databasen tillsammans med det som stod förut,
    // och går att läsa tillbaka. Testet bevisar att migreringen och konfigurationen stämmer med entiteten.
    [Fact]
    public async Task SaveChanges_CorrectedIssue_StoresNewValuesAndWhatStoodBefore()
    {
        var loggedAt = DateTime.UtcNow.AddMinutes(-30);
        var correctedAt = DateTime.UtcNow;
        int issueId, firstCategoryId, secondCategoryId, userId;

        // Givet: ett problem som rättas på alla fyra fälten och sparas. Det ligger på en egen rutt och en egen terminal,
        // eftersom andra tester räknar problemen på seed-datans arbetsplatser.
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
            var route = new Route($"Testrutt Rättning {Guid.NewGuid():N}");
            db.Routes.Add(route);
            await db.SaveChangesAsync();
            var terminal = new Workplace(route.Id, WorkplaceType.Terminal, "Terminal Testrättning");
            db.Workplaces.Add(terminal);
            await db.SaveChangesAsync();
            var terminalId = terminal.Id;

            var categoryIds = await db.Categories.OrderBy(category => category.Id).Select(category => category.Id).Take(2).ToListAsync();
            firstCategoryId = categoryIds[0];
            secondCategoryId = categoryIds[1];
            userId = await db.Users.Select(user => user.Id).FirstAsync();

            var issue = new Issue(terminalId, departureId: null, firstCategoryId, userId, "Rättningsprov gate 41", "Fel text från början.", IssueSeverity.Low, loggedAt);
            await issues.AddAsync(issue);
            await issues.SaveChangesAsync();

            issue.Correct(userId, secondCategoryId, "Rättningsprov gate 14", "Rätt text efter rättningen.", IssueSeverity.High, correctedAt);
            await issues.SaveChangesAsync();
            issueId = issue.Id;
        }

        // När: problemet läses i ett nytt scope, alltså direkt ur databasen och inte ur minnet.
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var saved = await db.Issues.Include(issue => issue.Events).SingleAsync(issue => issue.Id == issueId);

            // Så: de nya värdena står på problemet.
            Assert.Equal(secondCategoryId, saved.CategoryId);
            Assert.Equal("Rättningsprov gate 14", saved.Location);
            Assert.Equal("Rätt text efter rättningen.", saved.Description);
            Assert.Equal(IssueSeverity.High, saved.Severity);
            Assert.Equal(2, saved.Version);

            // Och: historiken har rättningen, med det som stod förut.
            var correction = Assert.Single(saved.Events, issueEvent => issueEvent.Type == IssueEventType.Corrected);
            Assert.Equal(userId, correction.UserId);
            Assert.Equal(firstCategoryId, correction.PreviousCategoryId);
            Assert.Equal("Rättningsprov gate 41", correction.PreviousLocation);
            Assert.Equal("Fel text från början.", correction.PreviousDescription);
            Assert.Equal(IssueSeverity.Low, correction.PreviousSeverity);

            // Och: händelsen Skapad har inga tidigare värden. Kolumnerna är tomma för den.
            var created = Assert.Single(saved.Events, issueEvent => issueEvent.Type == IssueEventType.Created);
            Assert.Null(created.PreviousCategoryId);
            Assert.Null(created.PreviousLocation);
            Assert.Null(created.PreviousSeverity);
            Assert.Null(created.PreviousDescription);

            // Och: nivån är sparad som text i kolumnen, inte som ett tal.
            var stored = await db.Database.SqlQuery<string>($"""SELECT "PreviousSeverity" AS "Value" FROM "IssueEvents" WHERE "IssueId" = {issueId} AND "Type" = 'Corrected'""").SingleAsync();
            Assert.Equal("Low", stored);
        }
    }

    // US-1.8, tredje kriteriet: frågan som omräkningen använder lämnar andra problems platser
    // men aldrig problemets egen, och håller sig till arbetsplatsen, kategorin och tiderna.
    [Fact]
    public async Task GetOtherLocationsLoggedBetween_LeavesOutTheIssueItselfAndEverythingOutsideTheWindow()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Givet: en egen rutt med två arbetsplatser, som inga andra tester loggar på.
        var route = new Route($"Testrutt Omräkning {Guid.NewGuid():N}");
        db.Routes.Add(route);
        await db.SaveChangesAsync();
        var ship = new Workplace(route.Id, WorkplaceType.Ship, "M/S Testomräkning");
        var terminal = new Workplace(route.Id, WorkplaceType.Terminal, "Terminal Testomräkning");
        db.Workplaces.AddRange(ship, terminal);
        await db.SaveChangesAsync();

        var categoryIds = await db.Categories.OrderBy(category => category.Id).Select(category => category.Id).Take(2).ToListAsync();
        var userId = await db.Users.Select(user => user.Id).FirstAsync();
        var loggedAt = DateTime.UtcNow.AddHours(-1);
        var from = loggedAt.AddDays(-Issue.RecurrenceWindowDays);

        Issue Create(Workplace workplace, int categoryId, string location, DateTime at) =>
            new(workplace.Id, departureId: null, categoryId, userId, location, "Testbeskrivning.", IssueSeverity.Medium, at);

        var corrected = Create(ship, categoryIds[0], "Eget", loggedAt);
        db.Issues.AddRange(
            corrected,
            Create(ship, categoryIds[0], "Inom fönstret", loggedAt.AddDays(-3)),
            Create(ship, categoryIds[0], "För gammalt", from.AddMinutes(-1)),
            Create(ship, categoryIds[0], "Loggat efteråt", loggedAt.AddMinutes(5)),
            Create(ship, categoryIds[1], "Annan kategori", loggedAt.AddDays(-3)),
            Create(terminal, categoryIds[0], "Annan arbetsplats", loggedAt.AddDays(-3)));
        await db.SaveChangesAsync();

        // När: frågan ställs för problemet "Eget".
        var locations = await issues.GetOtherLocationsLoggedBetweenAsync(ship.Id, categoryIds[0], from, loggedAt, corrected.Id);

        // Så: bara det andra problemet inom fönstret kommer med.
        Assert.Equal(new[] { "Inom fönstret" }, locations);

        // Och: utan undantaget hade problemet hittat sig självt. Det visar att villkoret behövs.
        var withItself = await issues.GetLocationsLoggedBetweenAsync(ship.Id, categoryIds[0], from, loggedAt);
        Assert.Contains("Eget", withItself);
    }

    // US-1.4, tredje kriteriet: ett stängt problem syns inte bland de öppna.
    [Fact]
    public async Task GetOpenByWorkplace_Ship_LeavesOutClosedIssues()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var shipId = await GetWorkplaceIdAsync(scope, WorkplaceType.Ship);

        var list = await issues.GetOpenByWorkplaceAsync(shipId);

        // Så: det stängda wifi-problemet saknas, och hytt 7312 finns bara en gång
        // fast det också finns ett stängt problem i samma hytt.
        Assert.DoesNotContain(list, item => item.Location == "Lounge däck 9");
        Assert.Single(list, item => item.Location == "Hytt 7312");

        // Så: ingen rad i listan hör till ett stängt problem. Vi slår upp varje id i databasen och kontrollerar.
        var ids = list.Select(item => item.Id).ToList();
        Assert.False(await db.Issues.AnyAsync(issue => ids.Contains(issue.Id) && issue.Status != IssueStatus.Open));
    }

    // US-5.2 och US-1.7: fartygets lista innehåller bara fartygets problem, och terminalens bara terminalens.
    [Fact]
    public async Task GetOpenByWorkplace_ShipAndTerminal_NeverMixIssues()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var shipId = await GetWorkplaceIdAsync(scope, WorkplaceType.Ship);
        var terminalId = await GetWorkplaceIdAsync(scope, WorkplaceType.Terminal);

        var shipList = await issues.GetOpenByWorkplaceAsync(shipId);
        var terminalList = await issues.GetOpenByWorkplaceAsync(terminalId);

        // Så: terminalens problem finns i terminalens lista men inte i fartygets, och tvärtom.
        Assert.Contains(terminalList, item => item.Location == "Incheckning fil 3");
        Assert.DoesNotContain(shipList, item => item.Location == "Incheckning fil 3");
        Assert.Contains(shipList, item => item.Location == "Café däck 8");
        Assert.DoesNotContain(terminalList, item => item.Location == "Café däck 8");

        // Så: inget problem finns i båda listorna.
        Assert.Empty(shipList.Select(item => item.Id).Intersect(terminalList.Select(item => item.Id)));
    }

    // En arbetsplats utan problem, eller ett id som inte finns, ger en tom lista och inget fel.
    [Fact]
    public async Task GetOpenByWorkplace_UnknownWorkplace_ReturnsEmptyList()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();

        var list = await issues.GetOpenByWorkplaceAsync(workplaceId: 999_999);

        Assert.Empty(list);
    }

    // Wireframe V4: ett problem hämtas med namn i stället för id-nummer, och med hela sin historik i tidsordning.
    [Fact]
    public async Task GetDetails_OpenIssueWithComment_ReturnsIssueAndHistoryOldestFirst()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var shipId = await GetWorkplaceIdAsync(scope, WorkplaceType.Ship);
        var issueId = await GetIssueIdAsync(scope, "Hytt 7312", IssueStatus.Open);

        // När: det öppna problemet i hytt 7312 hämtas.
        var details = await issues.GetDetailsAsync(issueId);

        // Så: problemets egna uppgifter är med, och arbetsplatsen som avgör vem som får läsa det.
        Assert.NotNull(details);
        Assert.Equal(issueId, details.Id);
        Assert.Equal(shipId, details.WorkplaceId);
        Assert.Equal("M/S Nordvåg", details.WorkplaceName);
        Assert.Equal("Hytt 7312", details.Location);
        Assert.Equal("Hytt", details.CategoryName);
        Assert.Equal("Låset på hyttdörren går inte att låsa inifrån.", details.Description);
        Assert.Equal(IssueStatus.Open, details.Status);
        Assert.True(details.IsRecurring);
        Assert.Equal("Ida", details.CreatedByName);
        Assert.Equal(DateTimeKind.Utc, details.CreatedAt.Kind);

        // Så: historiken har två rader, äldst först: Ida loggade, sedan kommenterade Anton.
        Assert.Equal(2, details.History.Count);

        var created = details.History[0];
        Assert.Equal(IssueEventType.Created, created.Type);
        Assert.Equal(IssueStatus.Open, created.ToStatus);
        Assert.Null(created.Comment);
        Assert.Equal("Ida", created.UserName);
        Assert.Equal(details.CreatedAt, created.At);

        var comment = details.History[1];
        Assert.Equal(IssueEventType.Comment, comment.Type);
        Assert.Null(comment.ToStatus);
        Assert.Equal("Tekniker kallad. Gästen har fått byta hytt.", comment.Comment);
        Assert.Equal("Anton", comment.UserName);
        Assert.True(created.At < comment.At);
    }

    // KF-4: inget raderas. Ett stängt problem går fortfarande att hämta, och stängningen är sista raden i historiken.
    [Fact]
    public async Task GetDetails_ClosedIssue_ReturnsItWithClosingEventLast()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var issueId = await GetIssueIdAsync(scope, "Lounge däck 9", IssueStatus.Resolved);

        var details = await issues.GetDetailsAsync(issueId);

        Assert.NotNull(details);
        Assert.Equal(IssueStatus.Resolved, details.Status);

        var closing = details.History[^1];
        Assert.Equal(IssueEventType.Closed, closing.Type);
        Assert.Equal(IssueStatus.Resolved, closing.ToStatus);
        Assert.Equal("Routern startades om. Nätet fungerar igen.", closing.Comment);
        Assert.Equal("Anton", closing.UserName);
    }

    // Två problem på samma plats blandas inte ihop: det stängda i hytt 7312 har sin egen historik.
    [Fact]
    public async Task GetDetails_TwoIssuesAtSameLocation_KeepSeparateHistories()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();
        var openId = await GetIssueIdAsync(scope, "Hytt 7312", IssueStatus.Open);
        var closedId = await GetIssueIdAsync(scope, "Hytt 7312", IssueStatus.Resolved);

        var open = await issues.GetDetailsAsync(openId);
        var closed = await issues.GetDetailsAsync(closedId);

        // Så: det öppna har ingen stängning i sin historik, och det stängda har ingen kommentar om tekniker.
        Assert.NotNull(open);
        Assert.NotNull(closed);
        Assert.DoesNotContain(open.History, item => item.Type == IssueEventType.Closed);
        Assert.DoesNotContain(closed.History, item => item.Type == IssueEventType.Comment);
        Assert.Equal("Låset smordes och fungerade vid kontroll.", closed.History[^1].Comment);
    }

    // Ett id som inte finns ger null och inget fel. Vad som ska hända då bestämmer användningsfallet.
    [Fact]
    public async Task GetDetails_UnknownIssue_ReturnsNull()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var issues = scope.ServiceProvider.GetRequiredService<IIssueRepository>();

        var details = await issues.GetDetailsAsync(issueId: 999_999);

        Assert.Null(details);
    }

    // Hjälpmetod: slår upp id för ett problem i seed-datan på plats och status.
    // Bara problem på M/S Nordvåg räknas, eftersom andra testklasser kan ha lagt in egna problem på andra arbetsplatser.
    private static async Task<int> GetIssueIdAsync(AsyncServiceScope scope, string location, IssueStatus status)
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var shipId = await GetWorkplaceIdAsync(scope, WorkplaceType.Ship);
        return await db.Issues
            .Where(issue => issue.WorkplaceId == shipId && issue.Location == location && issue.Status == status)
            .Select(issue => issue.Id)
            .SingleAsync();
    }

    // Hjälpmetod: slår upp id för fartyget eller terminalen i seed-datan.
    // Id-numren delas ut av databasen, så testerna ska inte anta att fartyget har id 1.
    private static async Task<int> GetWorkplaceIdAsync(AsyncServiceScope scope, WorkplaceType type)
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Arbetsplatsen slås upp på sitt namn i seed-datan. Andra testklasser kan ha lagt till fler fartyg.
        var name = type == WorkplaceType.Ship ? "M/S Nordvåg" : "Terminal Göteborg";
        return await db.Workplaces.Where(workplace => workplace.Name == name).Select(workplace => workplace.Id).SingleAsync();
    }
}
