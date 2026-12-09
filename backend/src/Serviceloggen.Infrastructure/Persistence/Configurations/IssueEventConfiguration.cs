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

        // Typen sparas som text ("Created", "Comment" eller "Closed").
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

        // Användaren som gjorde händelsen.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(issueEvent => issueEvent.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
