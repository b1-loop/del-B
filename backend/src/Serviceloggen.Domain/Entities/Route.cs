namespace Serviceloggen.Domain.Entities;

// En rutt är en sträcka som fartygen kör, t.ex. Göteborg–Frederikshavn.
// Arbetsplatser (fartyg och terminaler) hör till en rutt, och den ruttansvariga
// får läsa allt på sina rutter men inte ändra något (US-5.2).
public class Route
{
    // Databasens nyckel. Det är det här numret som Workplace.RouteId pekar på.
    public int Id { get; private set; }

    // Namnet som visas i appen, t.ex. "Göteborg–Frederikshavn".
    public string Name { get; private set; }

    // Skapar en ny rutt. En rutt utan namn kan inte finnas.
    public Route(string name)
    {
        // Kastar ett fel om namnet saknas eller bara består av mellanslag.
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        // Mellanslag i början och slutet tas bort innan namnet sparas.
        Name = name.Trim();
    }
}
