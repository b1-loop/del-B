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
    // Namnet på rutten som arbetsplatsen hör till, t.ex. "Göteborg–Kiel".
    string RouteName,
    // Avgången som pågår just nu. Null för en terminal, och för ett fartyg som ligger i hamn.
    OngoingDeparture? OngoingDeparture);

// En pågående avgång, med det som rubriken behöver. Tiderna är i UTC.
public record OngoingDeparture(int Id, DateTime DepartsAt, DateTime ArrivesAt);
