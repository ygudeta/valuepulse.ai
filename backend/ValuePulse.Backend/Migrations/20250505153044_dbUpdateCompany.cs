using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class dbUpdateCompany : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Connections_CompanyDB_CompanyId",
                table: "Connections");

            migrationBuilder.DropForeignKey(
                name: "FK_Users_CompanyDB_CompanyId",
                table: "Users");

            migrationBuilder.DropPrimaryKey(
                name: "PK_CompanyDB",
                table: "CompanyDB");

            migrationBuilder.RenameTable(
                name: "CompanyDB",
                newName: "Companies");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Companies",
                table: "Companies",
                column: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Connections_Companies_CompanyId",
                table: "Connections",
                column: "CompanyId",
                principalTable: "Companies",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Companies_CompanyId",
                table: "Users",
                column: "CompanyId",
                principalTable: "Companies",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Connections_Companies_CompanyId",
                table: "Connections");

            migrationBuilder.DropForeignKey(
                name: "FK_Users_Companies_CompanyId",
                table: "Users");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Companies",
                table: "Companies");

            migrationBuilder.RenameTable(
                name: "Companies",
                newName: "CompanyDB");

            migrationBuilder.AddPrimaryKey(
                name: "PK_CompanyDB",
                table: "CompanyDB",
                column: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Connections_CompanyDB_CompanyId",
                table: "Connections",
                column: "CompanyId",
                principalTable: "CompanyDB",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Users_CompanyDB_CompanyId",
                table: "Users",
                column: "CompanyId",
                principalTable: "CompanyDB",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
