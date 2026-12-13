using Serviceloggen.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Handovers;
using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.Infrastructure.Persistence.Repositories;

// Sparar och läser överlämningar med EF Core. Uppfyller kontraktet IHandoverRepository från Application.
public class HandoverRepository : IHandoverRepository
{
    private readonly AppDbContext _db;

    public HandoverRepository(AppDbContext db)
    {
        _db = db;
    }

    // AnyAsync frågar bara "finns det någon rad?" och hämtar ingen data.
    public async Task<bool> ExistsForShiftAsync(int shiftId)
    {
        return await _db.Handovers.AnyAsync(handover => handover.FromShiftId == shiftId);
    }

    // Sparar en ny överlämning (US-2.1).
    public async Task AddAsync(Handover handover)
    {
        // Add lägger överlämningen i kön av ändringar. Raderna i kopplingstabellen, en per problem som följde med,
        // hänger på överlämningen och följer med av sig själva.
        _db.Handovers.Add(handover);

        try
        {
            // Allt sparas i en transaktion: överlämningen och hela listan med problem, eller ingenting.
            // En halv överlämning, där några problem saknas, kan alltså inte uppstå.
            await _db.SaveChangesAsync();
        }
        // Två anrop för samma skift i exakt samma ögonblick hinner båda förbi kontrollen i HandoverService,
        // eftersom ingen av överlämningarna är sparad när den andra frågar. Då är det databasens unika index
        // på FromShiftId som stoppar den andra. PostgreSQL svarar med felkoden 23505 ("unique violation").
        // "when" gör att bara just det felet fångas. Alla andra databasfel går vidare som vanligt och blir 500.
        // Felet görs om till samma DomainException som kontrollen ger, så att svaret blir 400 med en begriplig text.
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new DomainException(HandoverService.AlreadyHandedOver);
        }
    }

    // Hämtar överlämningarna som väntar på att användaren ska kvittera dem, äldst först (US-2.2).
    public async Task<IReadOnlyList<HandoverDetails>> GetPendingForAsync(int userId, int? workplaceId)
    {
        var pending = AddressedTo(userId, workplaceId)
            // Bara okvitterade. En kvitterad överlämning väntar inte på någon.
            .Where(handover => handover.AcknowledgedAt == null)
            // Äldst först, så att den som har väntat längst hamnar överst. Id avgör om två har exakt samma tid.
            .OrderBy(handover => handover.HandedOverAt)
            .ThenBy(handover => handover.Id);

        return await ToDetailsAsync(pending);
    }

    // Hämtar de senaste överlämningarna som användaren själv har gjort, nyast först (US-2.2, andra kriteriet).
    public async Task<IReadOnlyList<HandoverDetails>> GetSentByAsync(int userId, int limit)
    {
        var sent = _db.Handovers
            .Where(handover => handover.HandedOverById == userId)
            // Nyast först. Id avgör om två har exakt samma tid.
            .OrderByDescending(handover => handover.HandedOverAt)
            .ThenByDescending(handover => handover.Id)
            // Take begränsar svaret i databasen, så att inte hela historiken hämtas för att visa de senaste.
            .Take(limit);

        return await ToDetailsAsync(sent);
    }

    // Hämtar en överlämning som entitet, för att kunna kvittera den, men bara om den är riktad till användaren.
    // Här används inte AsNoTracking: EF Core ska komma ihåg hur överlämningen såg ut när den hämtades,
    // så att kvitteringen kan sparas och jämföras med det.
    // En kvitterad överlämning hämtas också. Det är entiteten som säger nej till en andra kvittering,
    // och då får användaren veta varför i stället för ett allmänt "inte behörig".
    public async Task<Handover?> GetAddressedToAsync(int handoverId, int userId, int? workplaceId)
    {
        return await AddressedTo(userId, workplaceId)
            .SingleOrDefaultAsync(handover => handover.Id == handoverId);
    }

    // Skickar ändringarna på de hämtade överlämningarna till databasen.
    // Om någon annan har kvitterat samma överlämning sedan den hämtades stoppar samtidighetsmarkören
    // på AcknowledgedAt ändringen, och ingenting sparas. EF Cores eget fel får inte läcka in i Application,
    // så det görs om till samma DomainException som entiteten ger vid en andra kvittering.
    public async Task SaveChangesAsync()
    {
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainException(Handover.AlreadyAcknowledged);
        }
    }

    // Regeln för vilka överlämningar som är riktade till en användare. Den står på ett enda ställe
    // och används både av listan över väntande överlämningar och av kvitteringen, så att listan aldrig
    // kan visa något som sedan inte går att kvittera, eller tvärtom.
    // Metoden lämnar tillbaka en fråga som inte har körts än. Den som anropar bygger vidare på den.
    private IQueryable<Handover> AddressedTo(int userId, int? workplaceId)
    {
        return
            from handover in _db.Handovers
            // Skiftet som lämnade över behövs för att veta vilken arbetsplats överlämningen hör till.
            join fromShift in _db.Shifts on handover.FromShiftId equals fromShift.Id
            where
                // Aldrig ens egen: kvitteringen ska visa att någon annan har tagit emot informationen.
                handover.HandedOverById != userId
                && (handover.ToShiftId == null
                    // Inget mottagande skift: överlämningen är till skiftledarna på arbetsplatsen (UC-3, felflöde 5a).
                    // Har användaren ingen arbetsplats är workplaceId null, och då stämmer jämförelsen aldrig.
                    ? fromShift.WorkplaceId == workplaceId
                    // Annars bara till den som är skiftledare på det mottagande skiftet.
                    : _db.Shifts.Any(toShift => toShift.Id == handover.ToShiftId && toShift.ShiftLeaderId == userId))
            select handover;
    }
    // Gör om ett urval av överlämningar till läsmodellen HandoverDetails, i urvalets ordning.
    // Metoden är gemensam för alla frågor som visar överlämningar, så att de ser likadana ut.
    // "IQueryable" är en fråga som inte har körts än. Den som anropar bestämmer vilka överlämningar och i vilken
    // ordning, och här läggs det till vilka uppgifter som ska hämtas. Det görs med två frågor, som för ett problem
    // med sin historik: en enda fråga hade upprepat överlämningens uppgifter på en rad per problem.
    private async Task<IReadOnlyList<HandoverDetails>> ToDetailsAsync(IQueryable<Handover> handovers)
    {
        // Fråga 1: överlämningarna, med namnen i stället för användarnas id.
        var heads = await handovers
            .Select(handover => new
            {
                handover.Id,
                HandedOverByName = _db.Users
                    .Where(user => user.Id == handover.HandedOverById)
                    .Select(user => user.Name)
                    .First(),
                handover.HandedOverAt,
                handover.Comment,
                // Namnet på den som kvitterade. FirstOrDefault ger null när ingen har kvitterat.
                AcknowledgedByName = _db.Users
                    .Where(user => user.Id == handover.AcknowledgedById)
                    .Select(user => user.Name)
                    .FirstOrDefault(),
                handover.AcknowledgedAt,
            })
            .ToListAsync();

        // Fråga 2: problemen som följde med, för alla överlämningarna på en gång.
        var handoverIds = heads.Select(head => head.Id).ToList();
        var issues = await (
            from handover in _db.Handovers
            where handoverIds.Contains(handover.Id)
            // Den andra "from"-raden betyder "för varje rad i överlämningens lista över problem".
            from link in handover.Issues
            join issue in _db.Issues on link.IssueId equals issue.Id
            join category in _db.Categories on issue.CategoryId equals category.Id
            // Samma ordning som i listan över öppna problem: Hög svårighetsgrad först (S8),
            // sedan återkommande, sedan äldst först.
            orderby issue.Severity == IssueSeverity.High descending, issue.IsRecurring descending, issue.CreatedAt, issue.Id
            select new
            {
                HandoverId = handover.Id,
                // Statusen är den som gäller nu. Ett problem som har stängts efter överlämningen står kvar i listan,
                // men som stängt.
                Item = new HandoverIssueItem(issue.Id, issue.Location, category.Name, issue.IsRecurring, issue.Severity, issue.Status),
            })
            .ToListAsync();

        // ToLookup sorterar in problemen per överlämning. En överlämning utan problem får en tom lista.
        var issuesByHandover = issues.ToLookup(row => row.HandoverId, row => row.Item);

        // Sätter ihop de två svaren till läsmodellen.
        return heads
            .Select(head => new HandoverDetails(
                head.Id,
                head.HandedOverByName,
                head.HandedOverAt,
                head.Comment,
                head.AcknowledgedByName,
                head.AcknowledgedAt,
                issuesByHandover[head.Id].ToList()))
            .ToList();
    }
}
