using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Configurations;

// Beskriver hur entiteten Shift sparas i databasen,
// och kopplingarna till arbetsplatsen och skiftledaren.
public class ShiftConfiguration : IEntityTypeConfiguration<Shift>
{
    public void Configure(EntityTypeBuilder<Shift> builder)
    {
        // Ett index på arbetsplats och starttid tillsammans. Det gör det snabbt att hitta
        // det pågående skiftet och nästa skift på en arbetsplats (US-2.1).
        builder.HasIndex(shift => new { shift.WorkplaceId, shift.StartsAt });

        // Skiftet bemannar en arbetsplats.
        builder.HasOne<Workplace>()
            .WithMany()
            .HasForeignKey(shift => shift.WorkplaceId)
            .OnDelete(DeleteBehavior.Restrict);

        // Skiftledaren som ansvarar för skiftet. Att användaren verkligen har rollen skiftledare
        // kan en främmande nyckel inte kontrollera. Det ser seed-datan till.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(shift => shift.ShiftLeaderId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
