using Microsoft.EntityFrameworkCore.Migrations;
using ValuePulse.Backend.Models.API.Settings;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class companyPaymentAdded : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Counts>(
                name: "Counts",
                table: "Companies",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Payment>(
                name: "Payment",
                table: "Companies",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Counts",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "Payment",
                table: "Companies");
        }
    }
}
