using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Configurations;

// Beskriver hur entiteten Category sparas i databasen.
public class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        // Namnet måste finnas och får vara högst 50 tecken.
        builder.Property(category => category.Name)
            .IsRequired()
            .HasMaxLength(50);

        // Ett unikt index: databasen vägrar två kategorier med samma namn,
        // så att listan vid kategorivalet aldrig får dubbletter.
        builder.HasIndex(category => category.Name)
            .IsUnique();
    }
}
