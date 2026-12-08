using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Configurations;

// Beskriver hur entiteten Workplace sparas i databasen,
// och kopplingen till rutten som arbetsplatsen hör till.
public class WorkplaceConfiguration : IEntityTypeConfiguration<Workplace>
{
    public void Configure(EntityTypeBuilder<Workplace> builder)
    {
        // Namnet måste finnas och får vara högst 100 tecken.
        builder.Property(workplace => workplace.Name)
            .IsRequired()
            .HasMaxLength(100);

        // Typen sparas som text ("Ship" eller "Terminal") i stället för som en siffra.
        // Då går tabellen att läsa, och inget går sönder om ordningen i enumen ändras.
        builder.Property(workplace => workplace.Type)
            .HasConversion<string>()
            .HasMaxLength(20);

        // Relationen: en arbetsplats har en rutt, och en rutt har många arbetsplatser.
        // HasForeignKey gör RouteId till en främmande nyckel, så att databasen vägrar
        // spara en arbetsplats som pekar på en rutt som inte finns.
        builder.HasOne<Route>()
            .WithMany()
            .HasForeignKey(workplace => workplace.RouteId)
            // Restrict betyder att en rutt inte kan tas bort så länge den har arbetsplatser.
            // Standardvalet hade raderat arbetsplatserna också, och inget ska raderas (KF-4).
            .OnDelete(DeleteBehavior.Restrict);
    }
}
