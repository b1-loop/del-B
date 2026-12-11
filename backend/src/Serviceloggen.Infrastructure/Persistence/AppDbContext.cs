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

    // Kopplingen mellan rutter och ruttansvariga (US-5.2).
    public DbSet<RouteManager> RouteManagers => Set<RouteManager>();

    public DbSet<Workplace> Workplaces => Set<Workplace>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<User> Users => Set<User>();

    public DbSet<Departure> Departures => Set<Departure>();
    public DbSet<PassengerMessage> PassengerMessages => Set<PassengerMessage>();

    // Historiken (IssueEvent) har ingen egen DbSet. Den nås alltid genom sitt problem,
    // så att ingen kod kan ändra eller ta bort en händelse för sig (MB-2).
    public DbSet<Issue> Issues => Set<Issue>();

    public DbSet<Shift> Shifts => Set<Shift>();

    // Raderna i kopplingen till problem (HandoverIssue) nås på samma sätt genom sin överlämning.
    public DbSet<Handover> Handovers => Set<Handover>();

    // EF Core anropar metoden en gång, när den bygger upp sin bild av tabellerna.
    // "override" betyder att vi ersätter den tomma metod som finns i DbContext med vår egen.
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Letar upp alla konfigurationsklasser i det här projektet (t.ex. RouteConfiguration)
        // och kör dem. En ny konfigurationsklass börjar därför gälla utan att den här filen ändras.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
