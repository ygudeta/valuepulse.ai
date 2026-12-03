using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class WorkIqDocumentTabs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TabName",
                table: "WorkIqFiles",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TabOfId",
                table: "WorkIqFiles",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TabOrder",
                table: "WorkIqFiles",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TabName",
                table: "WorkIqFiles");

            migrationBuilder.DropColumn(
                name: "TabOfId",
                table: "WorkIqFiles");

            migrationBuilder.DropColumn(
                name: "TabOrder",
                table: "WorkIqFiles");
        }
    }
}
