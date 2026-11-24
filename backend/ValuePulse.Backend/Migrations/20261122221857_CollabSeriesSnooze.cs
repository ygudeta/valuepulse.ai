using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class CollabSeriesSnooze : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "OriginalStart",
                table: "CollabMeetings",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeriesExDates",
                table: "CollabMeetings",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SeriesId",
                table: "CollabMeetings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeriesRule",
                table: "CollabMeetings",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CollabSnoozes",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Address = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    MessageId = table.Column<string>(type: "character varying(998)", maxLength: 998, nullable: false),
                    Subject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Until = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    DoneAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollabSnoozes", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CollabMeetings_SeriesId",
                table: "CollabMeetings",
                column: "SeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_CollabSnoozes_DoneAt_Until",
                table: "CollabSnoozes",
                columns: new[] { "DoneAt", "Until" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CollabSnoozes");

            migrationBuilder.DropIndex(
                name: "IX_CollabMeetings_SeriesId",
                table: "CollabMeetings");

            migrationBuilder.DropColumn(
                name: "OriginalStart",
                table: "CollabMeetings");

            migrationBuilder.DropColumn(
                name: "SeriesExDates",
                table: "CollabMeetings");

            migrationBuilder.DropColumn(
                name: "SeriesId",
                table: "CollabMeetings");

            migrationBuilder.DropColumn(
                name: "SeriesRule",
                table: "CollabMeetings");
        }
    }
}
