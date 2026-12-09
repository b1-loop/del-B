using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Infrastructure.Persistence.Seeding;

namespace Serviceloggen.Infrastructure.Persistence;

// Gör databasen redo när appen startar: kör migreringar som saknas och fyller en tom databas med testdata.
// Klassen finns för att en tom databas ska kunna byggas upp bara genom att API:t startas,
// både lokalt och i drift. Program.cs avgör om den ska anropas.
public static class DatabaseInitializer
{
    // En extension method på IServiceProvider, alltså containern som delar ut registrerade tjänster.
    // Program.cs anropar den som app.Services.InitializeDatabaseAsync(...).
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, string testPassword)
    {
        // AppDbContext är scoped och delas normalt ut en per HTTP-anrop. Vid start finns inget anrop,
        // så vi öppnar ett eget scope. "await using" stänger det, och anslutningen, när metoden är klar.
        await using var scope = services.CreateAsyncScope();

        // Ber containern om en AppDbContext. GetRequiredService kastar ett fel om tjänsten inte är registrerad.
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Kör alla migreringar som databasen inte redan har. Är den aktuell händer ingenting.
        // Det är samma sak som kommandot "dotnet ef database update".
        await db.Database.MigrateAsync();

        // Fyller databasen med testdata om den är tom. Här läses klockan, en enda gång,
        // och tiden skickas vidare, så att seedern själv aldrig behöver fråga vad klockan är.
        var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
        await seeder.SeedAsync(testPassword, DateTime.UtcNow);
    }
}
