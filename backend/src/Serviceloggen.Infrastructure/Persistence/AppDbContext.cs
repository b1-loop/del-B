using Microsoft.EntityFrameworkCore;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence;

// AppDbContext är EF Cores bild av databasen. Genom den läser och sparar vi entiteterna.
// Klassen ligger i Infrastructure, eftersom den är det enda stället som känner till
// både våra entiteter och databasen. Domain och Application vet inte att EF Core finns.
// ": DbContext" betyder att klassen ärver allt som EF Core behöver, t.ex. SaveChanges.
public class AppDbContext : DbContext
{
    // Inställningarna (vilken databas, vilken anslutningssträng) skickas in utifrån.
    // Då kan API:t peka på PostgreSQL och testerna på en egen testdatabas, utan att klassen ändras.
    // ": base(options)" lämnar inställningarna vidare till EF Cores egen DbContext.
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    // Varje DbSet är ingången till en tabell. "=> Set<T>()" hämtar den från EF Core när någon frågar.
    public DbSet<Route> Routes => Set<Route>();

    public DbSet<Workplace> Workplaces => Set<Workplace>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<User> Users => Set<User>();

    public DbSet<Departure> Departures => Set<Departure>();

    // Historiken (IssueEvent) har ingen egen DbSet. Den nås alltid genom sitt problem,
    // så att ingen kod kan ändra eller ta bort en händelse för sig (MB-2).
    public DbSet<Issue> Issues => Set<Issue>();

    public DbSet<Shift> Shifts => Set<Shift>();

    // Raderna i kopplingen till problem (HandoverIssue) nås på samma sätt genom sin överlämning.
    public DbSet<Handover> Handovers => Set<Handover>();
}
