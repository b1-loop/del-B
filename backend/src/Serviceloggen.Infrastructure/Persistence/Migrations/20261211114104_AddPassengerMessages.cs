using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Serviceloggen.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPassengerMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PublicCode",
                table: "Departures",
                type: "character varying(8)",
                maxLength: 8,
                nullable: false,
                defaultValue: "");

            // Handskrivet tillägg. EF Core skrev migreringen så att alla avgångar som redan finns får en tom kod,
            // och direkt efter skapas ett unikt index. Det går inte: två tomma koder är två likadana.
            // Här får därför varje befintlig avgång en egen slumpad kod innan indexet skapas.
            //   - gen_random_uuid() är databasens säkra slumpkälla. Ur varje nytt uuid tas en byte (0-255).
            //   - "% 31" gör om talet till en plats i alfabetet, och substr plockar ut tecknet på den platsen.
            //   - generate_series(1, 8) upprepar det åtta gånger, och string_agg sätter ihop tecknen till en kod.
            //   - Villkoret d."Id" IS NOT NULL är alltid sant. Det finns för att frågan ska räknas om för varje rad.
            //     Utan en hänvisning till raden hade databasen räknat ut en enda kod och gett alla avgångar samma.
            // Alfabetet och längden är samma som i Departure.PublicCodeAlphabet och Departure.PublicCodeLength.
            // De står utskrivna här med flit: en migrering ska ge samma resultat även om koden ändras senare.
            migrationBuilder.Sql("""
                UPDATE "Departures" AS d
                SET "PublicCode" = (
                    SELECT string_agg(substr('abcdefghjkmnpqrstuvwxyz23456789', (get_byte(uuid_send(gen_random_uuid()), 0) % 31) + 1, 1), '')
                    FROM generate_series(1, 8)
                    WHERE d."Id" IS NOT NULL);
                """);

            // Standardvärdet (tom text) behövdes bara för att kunna lägga till kolumnen på rader som redan fanns.
            // Det tas bort, så att en avgång aldrig kan sparas utan kod av misstag.
            migrationBuilder.Sql("""ALTER TABLE "Departures" ALTER COLUMN "PublicCode" DROP DEFAULT;""");

            migrationBuilder.CreateTable(
                name: "PassengerMessages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DepartureId = table.Column<int>(type: "integer", nullable: false),
                    CreatedById = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    VisibleUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Removed = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PassengerMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PassengerMessages_Departures_DepartureId",
                        column: x => x.DepartureId,
                        principalTable: "Departures",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PassengerMessages_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Departures_PublicCode",
                table: "Departures",
                column: "PublicCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PassengerMessages_CreatedById",
                table: "PassengerMessages",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_PassengerMessages_DepartureId",
                table: "PassengerMessages",
                column: "DepartureId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PassengerMessages");

            migrationBuilder.DropIndex(
                name: "IX_Departures_PublicCode",
                table: "Departures");

            migrationBuilder.DropColumn(
                name: "PublicCode",
                table: "Departures");
        }
    }
}
