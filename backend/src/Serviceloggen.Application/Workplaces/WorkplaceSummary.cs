using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Workplaces;

// En rad i ruttansvarigs lista över arbetsplatser (US-5.2, beslut 30).
// En läsmodell, precis som WorkplaceOverview och OpenIssueItem.
public record WorkplaceSummary(
    // Arbetsplatsens id. Appen använder det för att hämta arbetsplatsens problem.
    int Id,
    // Namnet, t.ex. "M/S Nordvåg".
    string Name,
    // Fartyg eller terminal.
    WorkplaceType Type,
    // Id för rutten som arbetsplatsen ligger på. Appen använder det för att öppna ruttens mönstervy (US-3.2).
    int RouteId,
    // Namnet på rutten som arbetsplatsen ligger på. En ruttansvarig kan ha flera rutter.
    string RouteName,
    // Antalet öppna problem just nu, så att listan visar var det finns något att titta på.
    int OpenIssueCount);
