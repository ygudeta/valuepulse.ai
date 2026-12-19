using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class SchemaDrift : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SchemaChanges",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    TableKey = table.Column<string>(type: "text", nullable: false),
                    TableName = table.Column<string>(type: "text", nullable: false),
                    DetectedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    FromSnapshotId = table.Column<long>(type: "bigint", nullable: true),
                    ToSnapshotId = table.Column<long>(type: "bigint", nullable: false),
                    ChangesJson = table.Column<string>(type: "text", nullable: false),
                    Breaking = table.Column<int>(type: "integer", nullable: false),
                    Safe = table.Column<int>(type: "integer", nullable: false),
                    NotifiedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ReviewedBy = table.Column<long>(type: "bigint", nullable: true),
                    ReviewedByName = table.Column<string>(type: "text", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchemaChanges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SchemaRefreshes",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Error = table.Column<string>(type: "text", nullable: true),
                    Tables = table.Column<int>(type: "integer", nullable: false),
                    Changes = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchemaRefreshes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SchemaSnapshots",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    TableKey = table.Column<string>(type: "text", nullable: false),
                    TableName = table.Column<string>(type: "text", nullable: false),
                    TakenAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ColumnsJson = table.Column<string>(type: "text", nullable: false),
                    Dropped = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchemaSnapshots", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SchemaChanges_CompanyId_ConnectionId_TableKey_DetectedAt",
                table: "SchemaChanges",
                columns: new[] { "CompanyId", "ConnectionId", "TableKey", "DetectedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SchemaRefreshes_CompanyId_ConnectionId_At",
                table: "SchemaRefreshes",
                columns: new[] { "CompanyId", "ConnectionId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_SchemaSnapshots_CompanyId_ConnectionId_TableKey_TakenAt",
                table: "SchemaSnapshots",
                columns: new[] { "CompanyId", "ConnectionId", "TableKey", "TakenAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SchemaChanges");

            migrationBuilder.DropTable(
                name: "SchemaRefreshes");

            migrationBuilder.DropTable(
                name: "SchemaSnapshots");
        }
    }
}
