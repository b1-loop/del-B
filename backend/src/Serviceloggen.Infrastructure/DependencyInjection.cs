using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.Infrastructure;

// Samlar allt som Infrastructure behöver registrera för dependency injection.
// Klassen finns för att Program.cs i Api ska kunna säga "lägg till Infrastructure"
// utan att känna till EF Core eller PostgreSQL. Byter vi databas ändras bara den här filen.
// "static" betyder att klassen bara innehåller hjälpmetoder och aldrig skapas med new.
public static class DependencyInjection
{
    // En "extension method": ordet "this" framför första parametern gör att metoden
    // kan anropas som om den hörde till IServiceCollection, alltså builder.Services.AddInfrastructure(...).
    // IServiceCollection är listan över allt som appen kan dela ut till klasser som behöver det.
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString)
    {
        // Registrerar AppDbContext: när en klass ber om den skapas den med PostgreSQL och anslutningssträngen.
        // En ny AppDbContext skapas för varje HTTP-anrop och städas bort när anropet är klart.
        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));

        // Lämnar tillbaka listan, så att fler registreringar kan hakas på i en kedja.
        return services;
    }
}
