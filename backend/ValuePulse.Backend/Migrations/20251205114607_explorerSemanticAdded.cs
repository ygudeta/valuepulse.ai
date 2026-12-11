using Microsoft.EntityFrameworkCore.Migrations;
using ValuePulse.Backend.Models.DB;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class explorerSemanticAdded : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<ExplorerSemanticData>(
                name: "Semantic",
                table: "Explorers",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Semantic",
                table: "Explorers");
        }
    }
}
