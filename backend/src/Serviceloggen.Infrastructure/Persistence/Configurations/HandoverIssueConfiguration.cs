using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Configurations;

// Beskriver kopplingstabellen mellan överlämningar och problem.
// Kopplingen till överlämningen beskrivs i HandoverConfiguration, från överlämningens håll.
public class HandoverIssueConfiguration : IEntityTypeConfiguration<HandoverIssue>
{
    public void Configure(EntityTypeBuilder<HandoverIssue> builder)
    {
        // HandoverIssue har ingen egen DbSet, så tabellens namn anges här.
        builder.ToTable("HandoverIssues");

        // En sammansatt nyckel: paret (överlämning, problem) pekar ut raden.
        // Samma problem kan därför inte stå två gånger i samma överlämning.
        builder.HasKey(handoverIssue => new { handoverIssue.HandoverId, handoverIssue.IssueId });

        // Problemet som följde med.
        builder.HasOne<Issue>()
            .WithMany()
            .HasForeignKey(handoverIssue => handoverIssue.IssueId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
