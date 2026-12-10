using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Configurations;

// Beskriver hur entiteten Handover sparas i databasen: kopplingarna till skiften
// och användarna, och listan över problem som följde med.
public class HandoverConfiguration : IEntityTypeConfiguration<Handover>
{
    public void Configure(EntityTypeBuilder<Handover> builder)
    {
        // Kommentaren måste finnas. Längden hämtas från konstanten i Handover.
        builder.Property(handover => handover.Comment)
            .IsRequired()
            .HasMaxLength(Handover.MaxCommentLength);

        // AcknowledgedAt är en samtidighetsmarkör. När en kvittering sparas lägger EF Core till villkoret
        // "och bara om kolumnen fortfarande har värdet den hade när överlämningen hämtades", alltså tom.
        // Har någon annan hunnit kvittera under tiden ändras ingen rad, och EF Core kastar
        // DbUpdateConcurrencyException. Den första kvitteringen kan därför aldrig skrivas över.
        builder.Property(handover => handover.AcknowledgedAt)
            .IsConcurrencyToken();

        // IsAcknowledged räknas ut från AcknowledgedAt och ska inte bli en egen kolumn.
        builder.Ignore(handover => handover.IsAcknowledged);

        // Ett unikt index: ett skift kan bara lämnas över en gång.
        builder.HasIndex(handover => handover.FromShiftId)
            .IsUnique();

        // Skiftet som lämnar över.
        builder.HasOne<Shift>()
            .WithMany()
            .HasForeignKey(handover => handover.FromShiftId)
            .OnDelete(DeleteBehavior.Restrict);

        // Skiftet som tar emot. Kolumnen får vara tom om inget nästa skift är utsett (UC-3, felflöde 5a).
        builder.HasOne<Shift>()
            .WithMany()
            .HasForeignKey(handover => handover.ToShiftId)
            .OnDelete(DeleteBehavior.Restrict);

        // Skiftledaren som lämnade över.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(handover => handover.HandedOverById)
            .OnDelete(DeleteBehavior.Restrict);

        // Skiftledaren som kvitterade. Kolumnen är tom tills överlämningen är kvitterad.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(handover => handover.AcknowledgedById)
            .OnDelete(DeleteBehavior.Restrict);

        // Problemen som följde med: en överlämning har många rader i kopplingstabellen.
        builder.HasMany(handover => handover.Issues)
            .WithOne()
            .HasForeignKey(handoverIssue => handoverIssue.HandoverId)
            .OnDelete(DeleteBehavior.Restrict);

        // Issues är en skrivskyddad vy, så EF Core får gå direkt till det privata fältet _issues.
        builder.Navigation(handover => handover.Issues)
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
