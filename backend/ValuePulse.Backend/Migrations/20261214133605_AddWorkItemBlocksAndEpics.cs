using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkItemBlocksAndEpics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WorkItemBlocks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ItemId = table.Column<long>(type: "bigint", nullable: false),
                    Reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    UnblockerId = table.Column<long>(type: "bigint", nullable: true),
                    BlockedBy = table.Column<long>(type: "bigint", nullable: false),
                    BlockedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkItemBlocks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkItemEpics",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ItemId = table.Column<long>(type: "bigint", nullable: false),
                    EpicId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkItemEpics", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemBlocks_CompanyId",
                table: "WorkItemBlocks",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemBlocks_ItemId",
                table: "WorkItemBlocks",
                column: "ItemId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemEpics_CompanyId_EpicId",
                table: "WorkItemEpics",
                columns: new[] { "CompanyId", "EpicId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemEpics_ItemId",
                table: "WorkItemEpics",
                column: "ItemId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WorkItemBlocks");

            migrationBuilder.DropTable(
                name: "WorkItemEpics");
        }
    }
}
