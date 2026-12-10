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
        var pending =
            from handover in _db.Handovers
            // Skiftet som lämnade över behövs för att veta vilken arbetsplats överlämningen hör till.
            join fromShift in _db.Shifts on handover.FromShiftId equals fromShift.Id
            where
                // Bara okvitterade. En kvitterad överlämning väntar inte på någon.
                handover.AcknowledgedAt == null
                // Aldrig ens egen: kvitteringen ska visa att någon annan har tagit emot informationen.
                && handover.HandedOverById != userId
                && (handover.ToShiftId == null
                    // Inget mottagande skift: överlämningen visas för skiftledarna på arbetsplatsen (UC-3, felflöde 5a).
                    // Har användaren ingen arbetsplats är workplaceId null, och då stämmer jämförelsen aldrig.
                    ? fromShift.WorkplaceId == workplaceId
                    // Annars bara för den som är skiftledare på det mottagande skiftet.
                    : _db.Shifts.Any(toShift => toShift.Id == handover.ToShiftId && toShift.ShiftLeaderId == userId))
            // Äldst först, så att den som har väntat längst hamnar överst. Id avgör om två har exakt samma tid.
            orderby handover.HandedOverAt, handover.Id
            select handover;

        return await ToDetailsAsync(pending);
    }

    // De här två metoderna skrivs i nästa steg. Tills dess kastar de ett fel, så att ingen kan tro att de fungerar.
    public Task<Handover?> GetAddressedToAsync(int handoverId, int userId, int? workplaceId)
    {
        throw new NotImplementedException();
    }

    public Task SaveChangesAsync()
    {
        throw new NotImplementedException();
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
            // Samma ordning som i listan över öppna problem: återkommande först, sedan äldst först.
            orderby issue.IsRecurring descending, issue.CreatedAt, issue.Id
            select new
            {
                HandoverId = handover.Id,
                // Statusen är den som gäller nu. Ett problem som har stängts efter överlämningen står kvar i listan,
                // men som stängt.
                Item = new HandoverIssueItem(issue.Id, issue.Location, category.Name, issue.IsRecurring, issue.Status),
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
