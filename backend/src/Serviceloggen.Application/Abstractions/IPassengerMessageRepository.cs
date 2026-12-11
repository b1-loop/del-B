using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för att läsa avgångar och spara meddelanden till passagerarna.
// Gränssnittet ligger i Application och implementeras i Infrastructure, som alla andra repositories:
// tjänsten säger vad den behöver, och vet inte att svaret kommer från PostgreSQL.
public interface IPassengerMessageRepository
{
    // Hämtar en avgång. Svarar null om den inte finns.
    Task<Departure?> GetDepartureAsync(int departureId);

    // Sparar ett nytt meddelande. Efteråt har meddelandet fått sitt id.
    Task AddAsync(PassengerMessage message);
}
