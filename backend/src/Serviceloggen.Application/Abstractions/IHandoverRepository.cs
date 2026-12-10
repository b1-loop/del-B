using Serviceloggen.Application.Handovers;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för att spara och hämta överlämningar. Implementationen (HandoverRepository) ligger i Infrastructure.
// Gränssnittet har bara de metoder som används. Fler läggs till när en story behöver dem.
public interface IHandoverRepository
{
    // Sant om skiftet redan har lämnats över. Ett skift kan bara lämnas över en gång.
    Task<bool> ExistsForShiftAsync(int shiftId);

    // Sparar en ny överlämning tillsammans med listan över problemen som följde med (US-2.1).
    // Efter anropet har överlämningen fått sitt id från databasen.
    // Metoden kontrollerar inte vem som sparar. Det gör användningsfallet innan den anropas.
    Task AddAsync(Handover handover);

    // Hämtar överlämningarna som väntar på att användaren ska kvittera dem, äldst först (US-2.2).
    // En överlämning väntar på användaren om den är okvitterad, inte är användarens egen, och antingen
    // går till ett skift som användaren är skiftledare för, eller saknar mottagande skift och hör till
    // användarens arbetsplats (UC-3, felflöde 5a).
    // "workplaceId" är användarens arbetsplats. Metoden kontrollerar inte rollen. Det gör användningsfallet.
    Task<IReadOnlyList<HandoverDetails>> GetPendingForAsync(int userId, int? workplaceId);

    // Hämtar de senaste överlämningarna som användaren själv har gjort, nyast först och högst "limit" stycken.
    // Där syns om de är kvitterade, av vem och när (US-2.2, andra kriteriet).
    Task<IReadOnlyList<HandoverDetails>> GetSentByAsync(int userId, int limit);

    // Hämtar en överlämning som entitet, för att kunna kvittera den (US-2.2), men bara om den är riktad
    // till användaren. Regeln är densamma som i GetPendingForAsync, utom att kvitteringen inte spelar någon roll:
    // överlämningen är inte användarens egen, och går antingen till ett skift som användaren är skiftledare för
    // eller saknar mottagande skift och hör till användarens arbetsplats.
    // Svaret är null både när överlämningen inte finns och när den inte är riktad till användaren.
    // Den som anropar ska inte kunna se skillnaden.
    Task<Handover?> GetAddressedToAsync(int handoverId, int userId, int? workplaceId);

    // Skickar ändringarna på de hämtade överlämningarna till databasen, i en transaktion.
    Task SaveChangesAsync();
}
