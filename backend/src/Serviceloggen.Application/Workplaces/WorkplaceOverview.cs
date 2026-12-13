using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Workplaces;

// Det som rubriken i startvyn visar: vilken arbetsplats jag är på och, för ett fartyg, vilken avgång som pågår.
// En läsmodell, precis som OpenIssueItem: en färdig sammanställning från flera tabeller, utan regler.
public record WorkplaceOverview(
    // Arbetsplatsens id. Appen använder det för att hämta arbetsplatsens problem.
    int Id,
    // Namnet, t.ex. "M/S Nordvåg" eller "Terminal Göteborg".
    string Name,
    // Fartyg eller terminal.
    WorkplaceType Type,
    // Namnet på rutten som arbetsplatsen hör till, t.ex. "Göteborg–Frederikshavn".
    string RouteName,
    // Avgången som pågår just nu. Null för en terminal, och för ett fartyg som ligger i hamn.
    OngoingDeparture? OngoingDeparture);

// En pågående avgång, med det som rubriken behöver. Tiderna är i UTC.
// PublicCode är koden i adressen till passagerarsidan. Appen använder den för länken "Se som passagerare" (wireframe V7).
// Koden är inte hemlig för personalen: det är samma kod som passagerarna får i sin länk.
public record OngoingDeparture(int Id, DateTime DepartsAt, DateTime ArrivesAt, string PublicCode);
