using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class AddGlossaryGovernance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GlossaryGovernanceJson",
                table: "Products",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GlossaryGovernanceJson",
                table: "Products");
        }
    }
}
