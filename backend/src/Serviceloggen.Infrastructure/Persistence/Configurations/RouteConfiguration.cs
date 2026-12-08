using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Configurations;

// Beskriver hur entiteten Route sparas i databasen.
// Klassen finns för att reglerna om tabellen ska ligga i Infrastructure och inte i Domain.
// ": IEntityTypeConfiguration<Route>" är ett kontrakt som lovar metoden Configure,
// och det är så EF Core hittar klassen.
public class RouteConfiguration : IEntityTypeConfiguration<Route>
{
    // EF Core anropar metoden en gång vid start och skickar in en "byggare" för tabellen.
    public void Configure(EntityTypeBuilder<Route> builder)
    {
        // Namnet måste finnas och får vara högst 100 tecken.
        // "route => route.Name" pekar ut vilken egenskap regeln gäller.
        builder.Property(route => route.Name)
            .IsRequired()
            .HasMaxLength(100);
    }
}
