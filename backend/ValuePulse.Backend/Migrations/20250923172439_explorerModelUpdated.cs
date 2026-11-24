using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class explorerModelUpdated : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Query",
                table: "Explorers");

            migrationBuilder.RenameColumn(
                name: "Pin",
                table: "Explorers",
                newName: "Pinned");

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "Explorers",
                type: "character varying(255)",
                maxLength: 255,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<string>(
                name: "Input",
                table: "Explorers",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Note",
                table: "Explorers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceEntity",
                table: "Explorers",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SourceFrom",
                table: "Explorers",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Input",
                table: "Explorers");

            migrationBuilder.DropColumn(
                name: "Note",
                table: "Explorers");

            migrationBuilder.DropColumn(
                name: "SourceEntity",
                table: "Explorers");

            migrationBuilder.DropColumn(
                name: "SourceFrom",
                table: "Explorers");

            migrationBuilder.RenameColumn(
                name: "Pinned",
                table: "Explorers",
                newName: "Pin");

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "Explorers",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(255)",
                oldMaxLength: 255);

            migrationBuilder.AddColumn<string>(
                name: "Query",
                table: "Explorers",
                type: "jsonb",
                nullable: false,
                defaultValue: "");
        }
    }
}
