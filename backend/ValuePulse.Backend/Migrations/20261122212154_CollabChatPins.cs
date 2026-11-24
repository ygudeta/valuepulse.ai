using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class CollabChatPins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PinnedAt",
                table: "CollabMessages",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PinnedBy",
                table: "CollabMessages",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PinnedAt",
                table: "CollabMessages");

            migrationBuilder.DropColumn(
                name: "PinnedBy",
                table: "CollabMessages");
        }
    }
}
