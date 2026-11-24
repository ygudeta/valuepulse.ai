using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class WorkIqTeamSharesAccessRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WorkIqShares_FileId_UserId",
                table: "WorkIqShares");

            migrationBuilder.AddColumn<string>(
                name: "TeamKey",
                table: "WorkIqShares",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "WorkIqAccessRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    FileId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequesterId = table.Column<long>(type: "bigint", nullable: false),
                    Role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    DecidedBy = table.Column<long>(type: "bigint", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkIqAccessRequests", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqShares_CompanyId_TeamKey",
                table: "WorkIqShares",
                columns: new[] { "CompanyId", "TeamKey" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqShares_FileId_TeamKey",
                table: "WorkIqShares",
                columns: new[] { "FileId", "TeamKey" },
                unique: true,
                filter: "\"TeamKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqShares_FileId_UserId",
                table: "WorkIqShares",
                columns: new[] { "FileId", "UserId" },
                unique: true,
                filter: "\"TeamKey\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqAccessRequests_CompanyId_RequesterId",
                table: "WorkIqAccessRequests",
                columns: new[] { "CompanyId", "RequesterId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqAccessRequests_FileId_Status",
                table: "WorkIqAccessRequests",
                columns: new[] { "FileId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WorkIqAccessRequests");

            migrationBuilder.DropIndex(
                name: "IX_WorkIqShares_CompanyId_TeamKey",
                table: "WorkIqShares");

            migrationBuilder.DropIndex(
                name: "IX_WorkIqShares_FileId_TeamKey",
                table: "WorkIqShares");

            migrationBuilder.DropIndex(
                name: "IX_WorkIqShares_FileId_UserId",
                table: "WorkIqShares");

            migrationBuilder.DropColumn(
                name: "TeamKey",
                table: "WorkIqShares");

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqShares_FileId_UserId",
                table: "WorkIqShares",
                columns: new[] { "FileId", "UserId" },
                unique: true);
        }
    }
}
