namespace Serviceloggen.Application.Messages;

// Det som passagerarsidan visar (US-4.2, wireframe V8): vilken resa det gäller och de meddelanden som är aktiva.
// Sidan kräver ingen inloggning, så allt som står här är synligt för vem som helst som har länken.
// Därför finns här medvetet inga id-nummer, inga namn på personal och ingenting om problem (MB-4).
// Rutten och avgångstiden är tidtabellsuppgifter och finns med så att passageraren ser att sidan är rätt (beslut 73).
public record PublicDepartureMessages(
    // Ruttens namn, t.ex. "Göteborg–Frederikshavn".
    string RouteName,
    // När fartyget avgick eller avgår, i UTC.
    DateTime DepartsAt,
    // De aktiva meddelandena, nyast först.
    IReadOnlyList<PublicMessage> Messages);

// Ett meddelande så som en passagerare ser det: texten och när det skickades. Ingenting annat.
public record PublicMessage(string Text, DateTime SentAt);

// Det som tjänsten behöver veta om en avgång för att kunna svara passagerarsidan.
// En läsmodell från två tabeller (avgången och rutten). Den lämnar aldrig API:t: id-numret används bara
// för att hämta avgångens meddelanden.
public record PublicDeparture(int Id, string RouteName, DateTime DepartsAt);
