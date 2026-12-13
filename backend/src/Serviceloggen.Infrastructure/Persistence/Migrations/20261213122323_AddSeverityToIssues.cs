using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Serviceloggen.Infrastructure.Persistence.Migrations
{
    // Lägger till kolumnen Severity på problem (#90): Låg, Medel eller Hög (S3).
    /// <inheritdoc />
    public partial class AddSeverityToIssues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Handskriven ändring. EF Core föreslog en tom text som värde för problem som redan finns.
            // En tom text är ingen nivå, och appen hade kraschat när den läste ett sådant problem.
            // De befintliga problemen får därför "Medium". Ingen har bedömt dem som Medel: värdet är valt i efterhand
            // för att kolumnen ska kunna vara obligatorisk. Det står i docs/beslut.md.
            migrationBuilder.AddColumn<string>(
                name: "Severity",
                table: "Issues",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Medium");

            // Standardvärdet behövdes bara för raderna som redan fanns. Det tas bort,
            // så att ett nytt problem aldrig kan sparas utan att någon har valt en nivå.
            migrationBuilder.Sql("""ALTER TABLE "Issues" ALTER COLUMN "Severity" DROP DEFAULT;""");
        }

        // Down tar bort kolumnen igen. Svårighetsgraderna som har valts försvinner då.
        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Severity",
                table: "Issues");
        }
    }
}
