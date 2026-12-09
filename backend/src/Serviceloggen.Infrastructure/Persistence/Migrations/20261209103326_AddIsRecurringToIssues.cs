using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Serviceloggen.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddIsRecurringToIssues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsRecurring",
                table: "Issues",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsRecurring",
                table: "Issues");
        }
    }
}
