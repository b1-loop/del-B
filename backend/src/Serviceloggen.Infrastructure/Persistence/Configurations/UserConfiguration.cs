using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Configurations;

// Beskriver hur entiteten User sparas i databasen,
// och kopplingen till användarens arbetsplats.
public class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        // Anställningsnumret måste finnas och får vara högst 20 tecken.
        builder.Property(user => user.EmployeeNumber)
            .IsRequired()
            .HasMaxLength(20);

        // Ett unikt index: två användare kan inte ha samma anställningsnummer.
        // Indexet gör också uppslagningen vid inloggning snabb (US-5.1).
        builder.HasIndex(user => user.EmployeeNumber)
            .IsUnique();

        // Namnet måste finnas och får vara högst 100 tecken.
        builder.Property(user => user.Name)
            .IsRequired()
            .HasMaxLength(100);

        // Rollen sparas som text ("Staff", "ShiftLeader" ...) i stället för som en siffra.
        builder.Property(user => user.Role)
            .HasConversion<string>()
            .HasMaxLength(20);

        // Hashen av lösenordet måste finnas. 200 tecken rymmer hashen med god marginal.
        builder.Property(user => user.PasswordHash)
            .IsRequired()
            .HasMaxLength(200);

        // Relationen: en användare kan ha en arbetsplats, och en arbetsplats har många användare.
        // WorkplaceId är "int?", så kolumnen får vara tom för ruttansvarig och admin.
        builder.HasOne<Workplace>()
            .WithMany()
            .HasForeignKey(user => user.WorkplaceId)
            // En arbetsplats kan inte tas bort så länge den har användare.
            .OnDelete(DeleteBehavior.Restrict);
    }
}
