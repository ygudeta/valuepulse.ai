using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class AuditChannels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ActorType",
                table: "AccessEvents",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Channel",
                table: "AccessEvents",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequestId",
                table: "AccessEvents",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "Rows",
                table: "AccessEvents",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessEvents_CompanyId_AtUtc",
                table: "AccessEvents",
                columns: new[] { "CompanyId", "AtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AccessEvents_CompanyId_AtUtc",
                table: "AccessEvents");

            migrationBuilder.DropColumn(
                name: "ActorType",
                table: "AccessEvents");

            migrationBuilder.DropColumn(
                name: "Channel",
                table: "AccessEvents");

            migrationBuilder.DropColumn(
                name: "RequestId",
                table: "AccessEvents");

            migrationBuilder.DropColumn(
                name: "Rows",
                table: "AccessEvents");
        }
    }
}
