namespace Serviceloggen.Domain.Entities;

// En rad i kopplingen mellan rutter och ruttansvariga: "den här användaren ansvarar för den här rutten".
// En ruttansvarig kan ha flera rutter, och en rutt kan ha flera ruttansvariga,
// så kopplingen behöver en egen tabell (ER-diagrammet i Del A: USER }o--o{ ROUTE).
// Kopplingen avgör vad en ruttansvarig får läsa: bara arbetsplatserna på sina egna rutter (US-5.2).
public class RouteManager
{
    // Rutten som användaren ansvarar för.
    public int RouteId { get; private set; }

    // Användaren som ansvarar för rutten. Ska ha rollen ruttansvarig.
    // Det kan inte kontrolleras här, eftersom raden bara känner till användarens id och inte rollen.
    // Behörighetskontrollen i Application kräver därför både rätt roll och en rad i den här tabellen.
    public int UserId { get; private set; }

    // Skapar kopplingen. Båda id-numren måste höra till något som redan är sparat.
    public RouteManager(int routeId, int userId)
    {
        // Ett id som är 0 eller lägre betyder att rutten eller användaren inte har sparats än.
        // Databasen delar ut id-nummer från 1, så felet fångas här i stället för som ett svårläst databasfel.
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(routeId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);

        RouteId = routeId;
        UserId = userId;
    }
}
