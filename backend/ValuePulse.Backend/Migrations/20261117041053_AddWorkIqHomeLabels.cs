using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkIqHomeLabels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WorkIqLabels",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Color = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkIqLabels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkIqUserFiles",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FileId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    OpenedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    EditedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkIqUserFiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkIqUserFiles_WorkIqFiles_FileId",
                        column: x => x.FileId,
                        principalTable: "WorkIqFiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkIqFileLabels",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    LabelId = table.Column<long>(type: "bigint", nullable: false),
                    FileId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkIqFileLabels", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkIqFileLabels_WorkIqFiles_FileId",
                        column: x => x.FileId,
                        principalTable: "WorkIqFiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_WorkIqFileLabels_WorkIqLabels_LabelId",
                        column: x => x.LabelId,
                        principalTable: "WorkIqLabels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqFileLabels_FileId",
                table: "WorkIqFileLabels",
                column: "FileId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqFileLabels_LabelId_FileId",
                table: "WorkIqFileLabels",
                columns: new[] { "LabelId", "FileId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqLabels_CompanyId_UserId",
                table: "WorkIqLabels",
                columns: new[] { "CompanyId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqUserFiles_FileId_UserId",
                table: "WorkIqUserFiles",
                columns: new[] { "FileId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkIqUserFiles_UserId",
                table: "WorkIqUserFiles",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WorkIqFileLabels");

            migrationBuilder.DropTable(
                name: "WorkIqUserFiles");

            migrationBuilder.DropTable(
                name: "WorkIqLabels");
        }
    }
}
