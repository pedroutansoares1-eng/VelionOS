using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GestPro.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropContactLeadsCreatedAtUtcIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ContactLeads_CreatedAtUtc",
                table: "ContactLeads");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_ContactLeads_CreatedAtUtc",
                table: "ContactLeads",
                column: "CreatedAtUtc");
        }
    }
}
