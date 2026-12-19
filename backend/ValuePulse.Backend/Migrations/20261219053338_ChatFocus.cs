using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class ChatFocus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CollabChannelLevels",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    Level = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollabChannelLevels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CollabFocus",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Emoji = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    StatusText = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    StatusUntil = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Dnd = table.Column<bool>(type: "boolean", nullable: false),
                    DndUntil = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CalendarStatus = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollabFocus", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CollabSectionItems",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    SectionId = table.Column<long>(type: "bigint", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollabSectionItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CollabSections",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Collapsed = table.Column<bool>(type: "boolean", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollabSections", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CollabStars",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollabStars", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CollabChannelLevels_UserId_ChannelId",
                table: "CollabChannelLevels",
                columns: new[] { "UserId", "ChannelId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CollabFocus_UserId",
                table: "CollabFocus",
                column: "UserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CollabSectionItems_SectionId",
                table: "CollabSectionItems",
                column: "SectionId");

            migrationBuilder.CreateIndex(
                name: "IX_CollabSectionItems_UserId_ChannelId",
                table: "CollabSectionItems",
                columns: new[] { "UserId", "ChannelId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CollabSections_UserId",
                table: "CollabSections",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_CollabStars_UserId_ChannelId",
                table: "CollabStars",
                columns: new[] { "UserId", "ChannelId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CollabChannelLevels");

            migrationBuilder.DropTable(
                name: "CollabFocus");

            migrationBuilder.DropTable(
                name: "CollabSectionItems");

            migrationBuilder.DropTable(
                name: "CollabSections");

            migrationBuilder.DropTable(
                name: "CollabStars");
        }
    }
}
