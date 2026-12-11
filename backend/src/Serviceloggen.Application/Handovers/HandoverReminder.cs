using Serviceloggen.Application.Metrics;

namespace Serviceloggen.Application.Handovers;

// Regeln för när en överlämning ska ge en påminnelse (US-2.3, UC-4 felflöde 3a):
// "Givet en överlämning som inte är kvitterad efter 30 minuter, när jag är inloggad, så ser jag en påminnelse."
// Klassen är statisk och har inget tillstånd: samma indata ger alltid samma svar. Klockan skickas in
// som parameter, så att regeln går att testa utan att vänta en halvtimme.
// Den ligger i Application, eftersom den är en regel för hur appen används och inte rör databas eller HTTP.
public static class HandoverReminder
{
    // Avgör om en överlämning är försenad: den är inte kvitterad, och mer än 30 minuter har gått sedan den gjordes.
    // Gränsen är samma konstant som mätvärdet "kvitterad inom 30 minuter" använder. Då kan påminnelsen och
    // mätvärdet aldrig säga olika saker om samma överlämning. Exakt 30 minuter räknas som i tid, precis som där.
    public static bool IsOverdue(DateTime handedOverAtUtc, DateTime? acknowledgedAtUtc, DateTime utcNow)
    {
        // En kvitterad överlämning är aldrig försenad, hur gammal den än är. Det finns inget kvar att påminna om.
        if (acknowledgedAtUtc is not null)
        {
            return false;
        }

        return utcNow - handedOverAtUtc > MetricsCalculator.AcknowledgeTarget;
    }
}
