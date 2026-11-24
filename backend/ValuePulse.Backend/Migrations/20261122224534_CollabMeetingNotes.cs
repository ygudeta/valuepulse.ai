using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class CollabMeetingNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Language",
                table: "CollabRecordings",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NotesTo",
                table: "CollabRecordings",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AutoNotes",
                table: "CollabMeetings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "NotesLanguage",
                table: "CollabMeetings",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NotesTo",
                table: "CollabMeetings",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Language",
                table: "CollabRecordings");

            migrationBuilder.DropColumn(
                name: "NotesTo",
                table: "CollabRecordings");

            migrationBuilder.DropColumn(
                name: "AutoNotes",
                table: "CollabMeetings");

            migrationBuilder.DropColumn(
                name: "NotesLanguage",
                table: "CollabMeetings");

            migrationBuilder.DropColumn(
                name: "NotesTo",
                table: "CollabMeetings");
        }
    }
}
