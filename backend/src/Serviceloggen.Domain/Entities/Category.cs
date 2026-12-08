using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.Domain.Entities;

// En kategori klassar ett problem, t.ex. Hytt, Butik eller Skyltning.
// Kunden vill inte att säkerhetsfrågor loggas här, så kategorin "Säkerhet" får inte finnas (KF-9, US-1.2).
public class Category
{
    // Namnet som aldrig får användas. "const" betyder att värdet är fast och inte kan ändras när programmet körs.
    private const string ForbiddenName = "Säkerhet";

    // Databasens nyckel.
    public int Id { get; private set; }

    // Namnet som visas i listan när man loggar ett problem.
    public string Name { get; private set; }

    // Skapar en ny kategori. Namnet får inte vara tomt och inte vara "Säkerhet".
    public Category(string name)
    {
        // Ett tomt namn är ett programmeringsfel, eftersom kategorier bara läggs in av oss i seed-datan.
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        // Mellanslag i kanterna tas bort före jämförelsen, så att " Säkerhet " inte slinker igenom.
        var trimmedName = name.Trim();

        // OrdinalIgnoreCase jämför utan att bry sig om stora och små bokstäver,
        // så "säkerhet" och "SÄKERHET" stoppas också.
        if (string.Equals(trimmedName, ForbiddenName, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException(
                "Det får inte finnas någon kategori för säkerhet. Säkerhetsfrågor rapporteras i säkerhetsrapporteringen.");
        }

        Name = trimmedName;
    }
}
