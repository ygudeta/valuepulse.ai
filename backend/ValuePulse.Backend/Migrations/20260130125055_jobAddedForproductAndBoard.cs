using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class jobAddedForproductAndBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_JobExecutions_Connections_ConnectionId",
                table: "JobExecutions");

            migrationBuilder.AlterColumn<long>(
                name: "ConnectionId",
                table: "JobExecutions",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<string>(
                name: "BoardId",
                table: "JobExecutions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ProductId",
                table: "JobExecutions",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobExecutions_ProductId",
                table: "JobExecutions",
                column: "ProductId");

            migrationBuilder.AddForeignKey(
                name: "FK_JobExecutions_Connections_ConnectionId",
                table: "JobExecutions",
                column: "ConnectionId",
                principalTable: "Connections",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_JobExecutions_Products_ProductId",
                table: "JobExecutions",
                column: "ProductId",
                principalTable: "Products",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_JobExecutions_Connections_ConnectionId",
                table: "JobExecutions");

            migrationBuilder.DropForeignKey(
                name: "FK_JobExecutions_Products_ProductId",
                table: "JobExecutions");

            migrationBuilder.DropIndex(
                name: "IX_JobExecutions_ProductId",
                table: "JobExecutions");

            migrationBuilder.DropColumn(
                name: "BoardId",
                table: "JobExecutions");

            migrationBuilder.DropColumn(
                name: "ProductId",
                table: "JobExecutions");

            migrationBuilder.AlterColumn<long>(
                name: "ConnectionId",
                table: "JobExecutions",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_JobExecutions_Connections_ConnectionId",
                table: "JobExecutions",
                column: "ConnectionId",
                principalTable: "Connections",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
