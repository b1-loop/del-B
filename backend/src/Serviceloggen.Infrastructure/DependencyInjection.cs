using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Infrastructure.Persistence;
using Serviceloggen.Infrastructure.Persistence.Repositories;
using Serviceloggen.Infrastructure.Persistence.Seeding;
using Serviceloggen.Infrastructure.Security;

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
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        string connectionString,
        JwtSettings jwtSettings)
    {
        // Registrerar AppDbContext: när en klass ber om den skapas den med PostgreSQL och anslutningssträngen.
        // En ny AppDbContext skapas för varje HTTP-anrop och städas bort när anropet är klart.
        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));

        // Kopplar ihop kontraktet med klassen: den som ber om en IPasswordHasher får en IdentityPasswordHasher.
        // Singleton betyder att ett enda objekt delas av hela appen. Det går bra här,
        // eftersom klassen inte sparar något mellan anropen.
        services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();

        // JWT-inställningarna registreras som ett färdigt objekt, så att JwtTokenService kan be om dem
        // i sin konstruktor. Api använder samma objekt när den kontrollerar token som kommer in.
        services.AddSingleton(jwtSettings);

        // Den som ber om en ITokenService får en JwtTokenService. Singleton går bra,
        // eftersom klassen bara läser inställningarna och inte sparar något mellan anropen.
        services.AddSingleton<ITokenService, JwtTokenService>();

        // Den som ber om en IUserRepository får en UserRepository. Scoped, alltså en per HTTP-anrop,
        // eftersom den använder AppDbContext som också är scoped.
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IIssueRepository, IssueRepository>();
        services.AddScoped<IWorkplaceRepository, WorkplaceRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<IShiftRepository, ShiftRepository>();
        services.AddScoped<IHandoverRepository, HandoverRepository>();
        services.AddScoped<IPatternRepository, PatternRepository>();
        services.AddScoped<IMetricsRepository, MetricsRepository>();
        services.AddScoped<IPassengerMessageRepository, PassengerMessageRepository>();
        services.AddScoped<IAdminDepartureRepository, AdminDepartureRepository>();
        services.AddScoped<IAdminUserRepository, AdminUserRepository>();

        // Klassen som fyller en tom databas med testdata. Scoped, eftersom den använder AppDbContext,
        // som också är scoped. En tjänst får inte leva längre än det den är beroende av.
        services.AddScoped<DatabaseSeeder>();

        // Lämnar tillbaka listan, så att fler registreringar kan hakas på i en kedja.
        return services;
    }
}
