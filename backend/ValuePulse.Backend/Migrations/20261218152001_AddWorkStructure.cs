using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkStructure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WorkDependencies",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ItemId = table.Column<long>(type: "bigint", nullable: false),
                    BlockerId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkDependencies", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkItemProjects",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ItemId = table.Column<long>(type: "bigint", nullable: false),
                    ProjectId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkItemProjects", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkItemSchedules",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ItemId = table.Column<long>(type: "bigint", nullable: false),
                    ParentId = table.Column<long>(type: "bigint", nullable: true),
                    StartDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    EffortHours = table.Column<decimal>(type: "numeric(7,2)", precision: 7, scale: 2, nullable: true),
                    Repeat = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    RepeatedAsId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkItemSchedules", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkDependencies_CompanyId_BlockerId",
                table: "WorkDependencies",
                columns: new[] { "CompanyId", "BlockerId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkDependencies_ItemId_BlockerId",
                table: "WorkDependencies",
                columns: new[] { "ItemId", "BlockerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemProjects_CompanyId_ProjectId",
                table: "WorkItemProjects",
                columns: new[] { "CompanyId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemProjects_ItemId_ProjectId",
                table: "WorkItemProjects",
                columns: new[] { "ItemId", "ProjectId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemSchedules_CompanyId_ParentId",
                table: "WorkItemSchedules",
                columns: new[] { "CompanyId", "ParentId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemSchedules_ItemId",
                table: "WorkItemSchedules",
                column: "ItemId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WorkDependencies");

            migrationBuilder.DropTable(
                name: "WorkItemProjects");

            migrationBuilder.DropTable(
                name: "WorkItemSchedules");
        }
    }
}
