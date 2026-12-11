using Serviceloggen.Application.Messages;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för att läsa avgångar och spara meddelanden till passagerarna.
// Gränssnittet ligger i Application och implementeras i Infrastructure, som alla andra repositories:
// tjänsten säger vad den behöver, och vet inte att svaret kommer från PostgreSQL.
public interface IPassengerMessageRepository
{
    // Hämtar en avgång. Svarar null om den inte finns.
    Task<Departure?> GetDepartureAsync(int departureId);

    // Hämtar det passagerarsidan behöver om avgången med en viss publik kod. Svarar null om koden inte finns.
    Task<PublicDeparture?> GetPublicDepartureAsync(string publicCode);

    // Hämtar alla meddelanden som har skickats för en avgång, även de som har gått ut eller tagits bort.
    // Vilka som visas avgör tjänsten, med regeln i entiteten.
    Task<IReadOnlyList<PassengerMessage>> GetByDepartureAsync(int departureId);

    // Hämtar ett meddelande för att ändra det. Svarar null om det inte finns.
    Task<PassengerMessage?> GetByIdAsync(int messageId);

    // Sparar ändringar på meddelanden som har hämtats med GetByIdAsync.
    Task SaveChangesAsync();

    // Sparar ett nytt meddelande. Efteråt har meddelandet fått sitt id.
    Task AddAsync(PassengerMessage message);
}
