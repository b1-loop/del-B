using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Configurations;

// Beskriver hur entiteten Departure sparas i databasen,
// och kopplingarna till rutten och fartyget.
// Tiderna behöver ingen egen regel: drivrutinen sparar dem med tidszon och kräver UTC.
public class DepartureConfiguration : IEntityTypeConfiguration<Departure>
{
    public void Configure(EntityTypeBuilder<Departure> builder)
    {
        // Relationen till rutten: en avgång går på en rutt, och en rutt har många avgångar.
        builder.HasOne<Route>()
            .WithMany()
            .HasForeignKey(departure => departure.RouteId)
            .OnDelete(DeleteBehavior.Restrict);

        // Relationen till fartyget: ShipId pekar på en rad i tabellen för arbetsplatser.
        // Att arbetsplatsen är ett fartyg och inte en terminal kan databasen inte kontrollera
        // med en främmande nyckel. Det ser seed-datan till.
        builder.HasOne<Workplace>()
            .WithMany()
            .HasForeignKey(departure => departure.ShipId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
