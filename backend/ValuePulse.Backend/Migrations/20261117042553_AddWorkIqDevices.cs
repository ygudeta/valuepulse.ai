using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkIqDevices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WorkIqDevices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Platform = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    LocalPath = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    RootFolderId = table.Column<Guid>(type: "uuid", nullable: true),
                    PairCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    PairExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    TokenHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    PairedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    LastSeenAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    LastSyncAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    FilesSynced = table.Column<int>(type: "integer", nullable: false),
                    BytesSynced = table.Column<long>(type: "bigint", nullable: false),
                    RevokedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkIqDevices", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqDevices_CompanyId_UserId",
                table: "WorkIqDevices",
                columns: new[] { "CompanyId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqDevices_PairCode",
                table: "WorkIqDevices",
                column: "PairCode");

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqDevices_TokenHash",
                table: "WorkIqDevices",
                column: "TokenHash");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WorkIqDevices");
        }
    }
}
