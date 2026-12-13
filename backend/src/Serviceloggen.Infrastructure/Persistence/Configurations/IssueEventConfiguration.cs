using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Configurations;

// Beskriver hur en rad i historiken sparas i databasen.
// Kopplingen till problemet beskrivs i IssueConfiguration, från problemets håll.
public class IssueEventConfiguration : IEntityTypeConfiguration<IssueEvent>
{
    public void Configure(EntityTypeBuilder<IssueEvent> builder)
    {
        // IssueEvent har ingen egen DbSet, så tabellens namn anges här.
        builder.ToTable("IssueEvents");

        // Typen sparas som text ("Created", "Comment", "Closed" eller "Corrected").
        builder.Property(issueEvent => issueEvent.Type)
            .HasConversion<string>()
            .HasMaxLength(20);

        // Statusen som händelsen ledde till, som text. Kolumnen får vara tom för en vanlig kommentar.
        builder.Property(issueEvent => issueEvent.ToStatus)
            .HasConversion<string>()
            .HasMaxLength(30);

        // Kommentaren får vara tom (när problemet skapas) och är annars högst lika lång som domänen tillåter.
        builder.Property(issueEvent => issueEvent.Comment)
            .HasMaxLength(Issue.MaxCommentLength);

        // Det som stod förut vid en rättning (US-1.8, MB-7). Alla fyra kolumnerna får vara tomma:
        // de har bara ett värde för en rättning, och då bara för de fält som ändrades.
        // Texterna är högst lika långa som problemets egna fält, eftersom värdena kommer därifrån.
        builder.Property(issueEvent => issueEvent.PreviousLocation)
            .HasMaxLength(Issue.MaxLocationLength);

        builder.Property(issueEvent => issueEvent.PreviousDescription)
            .HasMaxLength(Issue.MaxDescriptionLength);

        // Svårighetsgraden sparas som text ("Low", "Medium" eller "High"), som på problemet.
        builder.Property(issueEvent => issueEvent.PreviousSeverity)
            .HasConversion<string>()
            .HasMaxLength(10);

        // Den tidigare kategorin är en främmande nyckel till Categories. Databasen säger då nej
        // till ett id som inte finns. Restrict betyder att en kategori som historiken pekar på inte kan tas bort.
        builder.HasOne<Category>()
            .WithMany()
            .HasForeignKey(issueEvent => issueEvent.PreviousCategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        // Användaren som gjorde händelsen.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(issueEvent => issueEvent.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
