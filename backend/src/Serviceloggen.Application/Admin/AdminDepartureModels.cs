namespace Serviceloggen.Application.Admin;

// Det som skickas in när admin lägger in en avgång (#49). Tiderna ska vara i UTC eller ha en tidszon.
// Rutten skickas inte in: den följer av fartyget. Koden till passagerarsidan slumpas av API:t.
// Frågetecknen gör att ett fält som saknas blir null och kan besvaras med ett begripligt fel.
public record CreateDepartureRequest(int? ShipId, DateTime? DepartsAt, DateTime? ArrivesAt);

// En avgång så som admin ser den i listan och i kvittot efter att den har lagts in.
// En läsmodell från tre tabeller: avgången, fartyget och rutten.
public record AdminDeparture(int Id, string ShipName, string RouteName, DateTime DepartsAt, DateTime ArrivesAt, string PublicCode);

// Ett fartyg som admin kan välja i formuläret, med rutten det går på.
public record AdminShip(int Id, string Name, int RouteId, string RouteName);