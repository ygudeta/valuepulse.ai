using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class CollabRecordingSocial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "NotesJson",
                table: "CollabRecordings",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ThumbFileId",
                table: "CollabRecordings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ViewCount",
                table: "CollabRecordings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Visibility",
                table: "CollabRecordings",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "CollabRecordingComments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RecordingId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    AtSeconds = table.Column<double>(type: "double precision", nullable: false),
                    Body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Emoji = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollabRecordingComments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CollabRecordingViews",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RecordingId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    FirstViewedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LastViewedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    WatchedSeconds = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollabRecordingViews", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CollabRecordingComments_RecordingId_AtSeconds",
                table: "CollabRecordingComments",
                columns: new[] { "RecordingId", "AtSeconds" });

            migrationBuilder.CreateIndex(
                name: "IX_CollabRecordingViews_RecordingId_UserId",
                table: "CollabRecordingViews",
                columns: new[] { "RecordingId", "UserId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CollabRecordingComments");

            migrationBuilder.DropTable(
                name: "CollabRecordingViews");

            migrationBuilder.DropColumn(
                name: "NotesJson",
                table: "CollabRecordings");

            migrationBuilder.DropColumn(
                name: "ThumbFileId",
                table: "CollabRecordings");

            migrationBuilder.DropColumn(
                name: "ViewCount",
                table: "CollabRecordings");

            migrationBuilder.DropColumn(
                name: "Visibility",
                table: "CollabRecordings");
        }
    }
}
