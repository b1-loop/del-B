using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Configurations;

// Beskriver hur entiteten Issue sparas i databasen: kolumnerna, kopplingarna till
// arbetsplats, avgång, kategori och användare, och historiken som hör till problemet.
public class IssueConfiguration : IEntityTypeConfiguration<Issue>
{
    public void Configure(EntityTypeBuilder<Issue> builder)
    {
        // Längderna hämtas från konstanterna i Issue, så att domänen och databasen alltid har samma gräns.
        builder.Property(issue => issue.Location)
            .IsRequired()
            .HasMaxLength(Issue.MaxLocationLength);

        builder.Property(issue => issue.Description)
            .IsRequired()
            .HasMaxLength(Issue.MaxDescriptionLength);

        // Statusen sparas som text ("Open", "Resolved" eller "CannotBeResolvedOnBoard").
        builder.Property(issue => issue.Status)
            .HasConversion<string>()
            .HasMaxLength(30);

        // Svårighetsgraden sparas också som text ("Low", "Medium" eller "High"), så att den går att läsa i databasen.
        // Tio tecken räcker för det längsta namnet. Kolumnen är obligatorisk: ett problem utan svårighetsgrad finns inte (S3).
        builder.Property(issue => issue.Severity)
            .HasConversion<string>()
            .HasMaxLength(10)
            .IsRequired();

        // Versionsnumret, som Issue ökar vid varje ändring (US-1.6, fjärde kriteriet).
        builder.Property(issue => issue.Version)
            // Problem som fanns innan kolumnen lades till får version 1, samma som ett nytt problem.
            .HasDefaultValue(1)
            // "Samtidighetsmarkör": när ett problem uppdateras lägger EF Core till villkoret
            // "WHERE Version = det värde jag läste". Har någon annan ändrat problemet under tiden träffar
            // uppdateringen ingen rad, och EF Core kastar DbUpdateConcurrencyException i stället för att skriva över.
            .IsConcurrencyToken();

        // Ett index på arbetsplats och status tillsammans. Det gör frågan
        // "alla öppna problem på min arbetsplats" snabb även när arkivet har vuxit (US-1.4).
        builder.HasIndex(issue => new { issue.WorkplaceId, issue.Status });

        // Problemet hör till en arbetsplats (KF-3).
        builder.HasOne<Workplace>()
            .WithMany()
            .HasForeignKey(issue => issue.WorkplaceId)
            .OnDelete(DeleteBehavior.Restrict);

        // Avgången där problemet upptäcktes. Kolumnen får vara tom, eftersom DepartureId är "int?" (US-1.7).
        builder.HasOne<Departure>()
            .WithMany()
            .HasForeignKey(issue => issue.DepartureId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Category>()
            .WithMany()
            .HasForeignKey(issue => issue.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        // Två kopplingar till samma tabell: den som loggade och den som stängde.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(issue => issue.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        // ClosedById får vara tom så länge problemet är öppet.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(issue => issue.ClosedById)
            .OnDelete(DeleteBehavior.Restrict);

        // Historiken: ett problem har många händelser, och varje händelse hör till ett problem.
        builder.HasMany(issue => issue.Events)
            .WithOne()
            .HasForeignKey(issueEvent => issueEvent.IssueId)
            // Ett problem kan inte tas bort så länge det har historik, och det har det alltid.
            // Det är databasens del av regeln att inget raderas (KF-4, MB-2).
            .OnDelete(DeleteBehavior.Restrict);

        // Events är en skrivskyddad vy. EF Core får därför gå direkt till det privata fältet _events
        // när historiken läses upp ur databasen. Övrig kod kan fortfarande bara läsa.
        builder.Navigation(issue => issue.Events)
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
