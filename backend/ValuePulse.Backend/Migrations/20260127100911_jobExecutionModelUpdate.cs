using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class jobExecutionModelUpdate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateTime>(
                name: "UpdatedAt",
                table: "JobExecutions",
                type: "timestamp without time zone",
                nullable: true,
                oldClrType: typeof(DateTime),
                oldType: "timestamp without time zone");

            migrationBuilder.AddColumn<long>(
                name: "ParentJobId",
                table: "JobExecutions",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobExecutions_ParentJobId",
                table: "JobExecutions",
                column: "ParentJobId");

            migrationBuilder.AddForeignKey(
                name: "FK_JobExecutions_JobExecutions_ParentJobId",
                table: "JobExecutions",
                column: "ParentJobId",
                principalTable: "JobExecutions",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_JobExecutions_JobExecutions_ParentJobId",
                table: "JobExecutions");

            migrationBuilder.DropIndex(
                name: "IX_JobExecutions_ParentJobId",
                table: "JobExecutions");

            migrationBuilder.DropColumn(
                name: "ParentJobId",
                table: "JobExecutions");

            migrationBuilder.AlterColumn<DateTime>(
                name: "UpdatedAt",
                table: "JobExecutions",
                type: "timestamp without time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified),
                oldClrType: typeof(DateTime),
                oldType: "timestamp without time zone",
                oldNullable: true);
        }
    }
}
