using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class AddJobExecutionHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "DurationMs",
                table: "JobExecutions",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Error",
                table: "JobExecutions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FinishedAt",
                table: "JobExecutions",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "StartedAt",
                table: "JobExecutions",
                type: "timestamp without time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DurationMs",
                table: "JobExecutions");

            migrationBuilder.DropColumn(
                name: "Error",
                table: "JobExecutions");

            migrationBuilder.DropColumn(
                name: "FinishedAt",
                table: "JobExecutions");

            migrationBuilder.DropColumn(
                name: "StartedAt",
                table: "JobExecutions");
        }
    }
}
