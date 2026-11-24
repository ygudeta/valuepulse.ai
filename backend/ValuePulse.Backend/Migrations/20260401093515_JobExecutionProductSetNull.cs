using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class JobExecutionProductSetNull : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_JobExecutions_Products_ProductId",
                table: "JobExecutions");

            migrationBuilder.AddForeignKey(
                name: "FK_JobExecutions_Products_ProductId",
                table: "JobExecutions",
                column: "ProductId",
                principalTable: "Products",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_JobExecutions_Products_ProductId",
                table: "JobExecutions");

            migrationBuilder.AddForeignKey(
                name: "FK_JobExecutions_Products_ProductId",
                table: "JobExecutions",
                column: "ProductId",
                principalTable: "Products",
                principalColumn: "Id");
        }
    }
}
