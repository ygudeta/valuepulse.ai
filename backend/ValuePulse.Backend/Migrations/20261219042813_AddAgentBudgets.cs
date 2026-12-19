using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class AddAgentBudgets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AgentBudgets",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    AgentUserId = table.Column<long>(type: "bigint", nullable: false),
                    DailyUsd = table.Column<decimal>(type: "numeric", nullable: true),
                    MonthlyUsd = table.Column<decimal>(type: "numeric", nullable: true),
                    WarnedDay = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    WarnedMonth = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedBy = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentBudgets", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AgentBudgets_CompanyId_AgentUserId",
                table: "AgentBudgets",
                columns: new[] { "CompanyId", "AgentUserId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AgentBudgets");
        }
    }
}
