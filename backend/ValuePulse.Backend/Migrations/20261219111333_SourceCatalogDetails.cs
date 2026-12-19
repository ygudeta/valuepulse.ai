using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class SourceCatalogDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SourceDetailAccepts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    DetailId = table.Column<long>(type: "bigint", nullable: false),
                    TableKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ColumnKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    PreviousText = table.Column<string>(type: "text", nullable: false),
                    AcceptedText = table.Column<string>(type: "text", nullable: false),
                    ById = table.Column<long>(type: "bigint", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SourceDetailAccepts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SourceDetails",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    Platform = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    TableKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ColumnKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SchemaName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TableName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ColumnName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Kind = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Value = table.Column<string>(type: "text", nullable: false),
                    ValueHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AppliedText = table.Column<string>(type: "text", nullable: true),
                    FirstSeenAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SyncedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RemovedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SourceDetails", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SourceSyncRuns",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    Platform = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Trigger = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ById = table.Column<long>(type: "bigint", nullable: true),
                    StartedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Added = table.Column<int>(type: "integer", nullable: false),
                    Updated = table.Column<int>(type: "integer", nullable: false),
                    Unchanged = table.Column<int>(type: "integer", nullable: false),
                    KeptEdit = table.Column<int>(type: "integer", nullable: false),
                    Skipped = table.Column<int>(type: "integer", nullable: false),
                    SkipsJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SourceSyncRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SourceSyncSettings",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    Frequency = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    LastRunAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    UpdatedById = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SourceSyncSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SourceDetailAccepts_DetailId",
                table: "SourceDetailAccepts",
                column: "DetailId");

            migrationBuilder.CreateIndex(
                name: "IX_SourceDetails_CompanyId_Kind_Name",
                table: "SourceDetails",
                columns: new[] { "CompanyId", "Kind", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_SourceDetails_ConnectionId_TableKey_ColumnKey_Kind_Name_Val~",
                table: "SourceDetails",
                columns: new[] { "ConnectionId", "TableKey", "ColumnKey", "Kind", "Name", "ValueHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SourceSyncRuns_ConnectionId_StartedAt",
                table: "SourceSyncRuns",
                columns: new[] { "ConnectionId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SourceSyncSettings_ConnectionId",
                table: "SourceSyncSettings",
                column: "ConnectionId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SourceDetailAccepts");

            migrationBuilder.DropTable(
                name: "SourceDetails");

            migrationBuilder.DropTable(
                name: "SourceSyncRuns");

            migrationBuilder.DropTable(
                name: "SourceSyncSettings");
        }
    }
}
