using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class ObjectExplorerSavedSets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExplorerSavedSets",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ProductId = table.Column<long>(type: "bigint", nullable: false),
                    EntityId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    QueryJson = table.Column<string>(type: "text", nullable: false),
                    KeysJson = table.Column<string>(type: "text", nullable: true),
                    CreatedById = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExplorerSavedSets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ExplorerSavedSetShares",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SavedSetId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    SharedById = table.Column<long>(type: "bigint", nullable: false),
                    SharedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExplorerSavedSetShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExplorerSavedSetShares_ExplorerSavedSets_SavedSetId",
                        column: x => x.SavedSetId,
                        principalTable: "ExplorerSavedSets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExplorerSavedSets_CompanyId_ProductId_CreatedById",
                table: "ExplorerSavedSets",
                columns: new[] { "CompanyId", "ProductId", "CreatedById" });

            migrationBuilder.CreateIndex(
                name: "IX_ExplorerSavedSetShares_SavedSetId_UserId",
                table: "ExplorerSavedSetShares",
                columns: new[] { "SavedSetId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExplorerSavedSetShares_UserId",
                table: "ExplorerSavedSetShares",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExplorerSavedSetShares");

            migrationBuilder.DropTable(
                name: "ExplorerSavedSets");
        }
    }
}
