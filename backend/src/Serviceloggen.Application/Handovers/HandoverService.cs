using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Application.Shifts;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Handovers;

// Användningsfallen som rör överlämning mellan skift (US-2.1, US-2.2).
// De ligger i en egen klass och inte i IssueService: överlämning är ett eget område med egna regler,
// och en klass som gör en sak är lättare att läsa och testa.
// Som i de andra tjänsterna börjar varje metod med att kontrollera att användaren får göra det hen ber om.
public class HandoverService
{
    // Texten när någon som inte är skiftledare försöker göra något med skift eller överlämningar.
    private const string OnlyShiftLeaders = "Bara skiftledare kan lämna över och kvittera skift.";

    private readonly IShiftRepository _shifts;

    public HandoverService(IShiftRepository shifts)
    {
        _shifts = shifts;
    }

    // Hämtar skiftet som användaren har just nu (UC-3, förvillkoret "har ett pågående skift").
    // Svaret är null om skiftledaren inte har något skift vid tidpunkten. Det är inget fel:
    // hen är ledig, eller skiftet har redan slutat.
    // Kastar ForbiddenException för alla andra roller än skiftledare (behörighetsmatrisen i Del A).
    // "utcNow" skickas in i stället för att läsas från klockan här, så att metoden går att testa med en fast tid.
    public async Task<OngoingShift?> GetMyShiftAsync(CurrentUser user, DateTime utcNow)
    {
        // Rollen står i token, så kontrollen kräver ingen fråga till databasen.
        if (user.Role != UserRole.ShiftLeader)
        {
            throw new ForbiddenException(OnlyShiftLeaders);
        }

        // Vems skift det gäller kommer från token, aldrig från anropet. Det finns inget id att byta ut.
        return await _shifts.GetOngoingForLeaderAsync(user.Id, utcNow);
    }
}
