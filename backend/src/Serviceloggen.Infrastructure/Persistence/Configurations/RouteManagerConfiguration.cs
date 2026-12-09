using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Configurations;

// Beskriver kopplingstabellen mellan rutter och ruttansvariga (US-5.2).
public class RouteManagerConfiguration : IEntityTypeConfiguration<RouteManager>
{
    public void Configure(EntityTypeBuilder<RouteManager> builder)
    {
        // En sammansatt nyckel: paret (rutt, användare) pekar ut raden.
        // Samma person kan därför inte stå två gånger som ansvarig för samma rutt.
        builder.HasKey(routeManager => new { routeManager.RouteId, routeManager.UserId });

        // Rutten som raden gäller. Restrict betyder att en rutt inte kan tas bort
        // så länge någon står som ansvarig för den.
        builder.HasOne<Route>()
            .WithMany()
            .HasForeignKey(routeManager => routeManager.RouteId)
            .OnDelete(DeleteBehavior.Restrict);

        // Användaren som ansvarar för rutten.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(routeManager => routeManager.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // Nyckeln börjar med RouteId och är därför snabb för frågan "vilka ansvarar för rutten?".
        // Den vanliga frågan går åt andra hållet: "vilka rutter har den här användaren?".
        // Ett eget index på UserId gör den snabb också.
        builder.HasIndex(routeManager => routeManager.UserId);
    }
}
