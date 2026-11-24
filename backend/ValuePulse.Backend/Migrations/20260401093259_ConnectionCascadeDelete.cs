using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class ConnectionCascadeDelete : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_JobExecutions_Connections_ConnectionId",
                table: "JobExecutions");

            migrationBuilder.DropForeignKey(
                name: "FK_Products_Connections_ConnectionId",
                table: "Products");

            migrationBuilder.AddForeignKey(
                name: "FK_JobExecutions_Connections_ConnectionId",
                table: "JobExecutions",
                column: "ConnectionId",
                principalTable: "Connections",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Products_Connections_ConnectionId",
                table: "Products",
                column: "ConnectionId",
                principalTable: "Connections",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_JobExecutions_Connections_ConnectionId",
                table: "JobExecutions");

            migrationBuilder.DropForeignKey(
                name: "FK_Products_Connections_ConnectionId",
                table: "Products");

            migrationBuilder.AddForeignKey(
                name: "FK_JobExecutions_Connections_ConnectionId",
                table: "JobExecutions",
                column: "ConnectionId",
                principalTable: "Connections",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Products_Connections_ConnectionId",
                table: "Products",
                column: "ConnectionId",
                principalTable: "Connections",
                principalColumn: "Id");
        }
    }
}
