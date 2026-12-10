using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Serviceloggen.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVersionToIssues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Issues",
                type: "integer",
                nullable: false,
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Version",
                table: "Issues");
        }
    }
}
