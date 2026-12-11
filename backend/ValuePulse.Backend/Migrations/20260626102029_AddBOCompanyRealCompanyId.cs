using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class AddBOCompanyRealCompanyId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "RealCompanyId",
                table: "BOCompanies",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_BOCompanies_RealCompanyId",
                table: "BOCompanies",
                column: "RealCompanyId");

            migrationBuilder.AddForeignKey(
                name: "FK_BOCompanies_Companies_RealCompanyId",
                table: "BOCompanies",
                column: "RealCompanyId",
                principalTable: "Companies",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BOCompanies_Companies_RealCompanyId",
                table: "BOCompanies");

            migrationBuilder.DropIndex(
                name: "IX_BOCompanies_RealCompanyId",
                table: "BOCompanies");

            migrationBuilder.DropColumn(
                name: "RealCompanyId",
                table: "BOCompanies");
        }
    }
}
