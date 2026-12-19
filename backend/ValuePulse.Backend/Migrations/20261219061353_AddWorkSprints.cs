using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkSprints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WorkBacklogRanks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ProjectId = table.Column<long>(type: "bigint", nullable: false),
                    ItemId = table.Column<long>(type: "bigint", nullable: false),
                    Rank = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkBacklogRanks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkItemPoints",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ItemId = table.Column<long>(type: "bigint", nullable: false),
                    Points = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkItemPoints", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkProjectSprints",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ProjectId = table.Column<long>(type: "bigint", nullable: false),
                    EnabledBy = table.Column<long>(type: "bigint", nullable: false),
                    EnabledAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkProjectSprints", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkSprintItems",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    SprintId = table.Column<long>(type: "bigint", nullable: false),
                    ItemId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkSprintItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkSprints",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ProjectId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Goal = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    StartDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    EndDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedBy = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RecordItems = table.Column<int>(type: "integer", nullable: true),
                    RecordPoints = table.Column<int>(type: "integer", nullable: true),
                    RecordDonePoints = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkSprints", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkBacklogRanks_CompanyId_ProjectId",
                table: "WorkBacklogRanks",
                columns: new[] { "CompanyId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkBacklogRanks_ItemId",
                table: "WorkBacklogRanks",
                column: "ItemId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemPoints_ItemId",
                table: "WorkItemPoints",
                column: "ItemId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkProjectSprints_ProjectId",
                table: "WorkProjectSprints",
                column: "ProjectId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkSprintItems_CompanyId_SprintId",
                table: "WorkSprintItems",
                columns: new[] { "CompanyId", "SprintId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkSprintItems_ItemId",
                table: "WorkSprintItems",
                column: "ItemId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkSprints_CompanyId_ProjectId",
                table: "WorkSprints",
                columns: new[] { "CompanyId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkSprints_Name",
                table: "WorkSprints",
                columns: new[] { "ProjectId", "Name" },
                unique: true,
                filter: "\"State\" <> 'Deleted'");

            migrationBuilder.CreateIndex(
                name: "IX_WorkSprints_OneActive",
                table: "WorkSprints",
                column: "ProjectId",
                unique: true,
                filter: "\"State\" = 'Active'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WorkBacklogRanks");

            migrationBuilder.DropTable(
                name: "WorkItemPoints");

            migrationBuilder.DropTable(
                name: "WorkProjectSprints");

            migrationBuilder.DropTable(
                name: "WorkSprintItems");

            migrationBuilder.DropTable(
                name: "WorkSprints");
        }
    }
}
