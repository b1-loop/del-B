using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Serviceloggen.Infrastructure.Persistence.Migrations
{
    // Byter ruttens namn från "Göteborg–Kiel" till "Göteborg–Frederikshavn" i en databas som redan finns (#89).
    // Rutten hette fel i Del A, och läraren påpekade det. Seed-datan lägger bara in rutten när den saknas,
    // så en databas som redan är fylld, som den i driften, får inte det nya namnet av sig själv.
    // Migreringen ändrar ingen tabell, bara innehållet i en rad.
    /// <inheritdoc />
    public partial class RenameRouteToFrederikshavn : Migration
    {
        // Up körs en gång per databas, när appen startar med den nya versionen.
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Villkoret träffar bara rutten med det gamla namnet. I en ny, tom databas finns ingen sådan rad,
            // och då gör satsen ingenting. Strecket i namnet är ett tankstreck (–), samma tecken som i seed-datan.
            migrationBuilder.Sql("""
                UPDATE "Routes" SET "Name" = 'Göteborg–Frederikshavn' WHERE "Name" = 'Göteborg–Kiel';
                """);

            // En av de påhittade överlämningarna i seed-datan nämnde Kiel i sin kommentar. Villkoret är hela
            // den texten, ordagrant, så en kommentar som en användare har skrivit själv rörs aldrig.
            migrationBuilder.Sql("""
                UPDATE "Handovers" SET "Comment" = 'Tekniker kommer ombord i Frederikshavn för wifi i baren.'
                WHERE "Comment" = 'Tekniker kommer ombord i Kiel för wifi i baren.';
                """);
        }

        // Down ångrar Up, om migreringen någon gång backas. Då får rutten tillbaka sitt gamla namn.
        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "Routes" SET "Name" = 'Göteborg–Kiel' WHERE "Name" = 'Göteborg–Frederikshavn';
                """);

            migrationBuilder.Sql("""
                UPDATE "Handovers" SET "Comment" = 'Tekniker kommer ombord i Kiel för wifi i baren.'
                WHERE "Comment" = 'Tekniker kommer ombord i Frederikshavn för wifi i baren.';
                """);
        }
    }
}
