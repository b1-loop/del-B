using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Serviceloggen.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPreviousValuesToIssueEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PreviousCategoryId",
                table: "IssueEvents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviousDescription",
                table: "IssueEvents",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviousLocation",
                table: "IssueEvents",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviousSeverity",
                table: "IssueEvents",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_IssueEvents_PreviousCategoryId",
                table: "IssueEvents",
                column: "PreviousCategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_IssueEvents_Categories_PreviousCategoryId",
                table: "IssueEvents",
                column: "PreviousCategoryId",
                principalTable: "Categories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_IssueEvents_Categories_PreviousCategoryId",
                table: "IssueEvents");

            migrationBuilder.DropIndex(
                name: "IX_IssueEvents_PreviousCategoryId",
                table: "IssueEvents");

            migrationBuilder.DropColumn(
                name: "PreviousCategoryId",
                table: "IssueEvents");

            migrationBuilder.DropColumn(
                name: "PreviousDescription",
                table: "IssueEvents");

            migrationBuilder.DropColumn(
                name: "PreviousLocation",
                table: "IssueEvents");

            migrationBuilder.DropColumn(
                name: "PreviousSeverity",
                table: "IssueEvents");
        }
    }
}
