using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.Infrastructure.Persistence.Configurations;

// Beskriver hur entiteten PassengerMessage sparas i databasen, och kopplingarna till avgången och avsändaren.
// Klassen ligger i Infrastructure, eftersom den handlar om tabeller och kolumner. Reglerna för vad
// ett meddelande får innehålla står i entiteten i Domain. Här upprepas bara det som databasen själv ska hålla fast.
public class PassengerMessageConfiguration : IEntityTypeConfiguration<PassengerMessage>
{
    public void Configure(EntityTypeBuilder<PassengerMessage> builder)
    {
        // Texten måste finnas. Längden hämtas från konstanten i PassengerMessage, så att gränsen på 200 tecken
        // bara står på ett ställe. Databasen nekar då en för lång text även om den kom förbi koden.
        builder.Property(message => message.Text)
            .IsRequired()
            .HasMaxLength(PassengerMessage.MaxTextLength);

        // Avgången som meddelandet gäller. EF Core lägger ett index på kolumnen, och det är den frågan
        // den publika sidan ställer: alla meddelanden för en viss avgång.
        // Restrict betyder att en avgång inte går att ta bort så länge den har meddelanden.
        builder.HasOne<Departure>()
            .WithMany()
            .HasForeignKey(message => message.DepartureId)
            .OnDelete(DeleteBehavior.Restrict);

        // Skiftledaren som skickade meddelandet.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(message => message.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
