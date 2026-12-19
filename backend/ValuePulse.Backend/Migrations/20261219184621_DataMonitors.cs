using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class DataMonitors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DataMonitorChecks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    MonitorId = table.Column<long>(type: "bigint", nullable: false),
                    CheckedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    AgeMinutes = table.Column<double>(type: "double precision", nullable: true),
                    RowCount = table.Column<long>(type: "bigint", nullable: true),
                    MaxAgeMinutes = table.Column<double>(type: "double precision", nullable: true),
                    LowRows = table.Column<long>(type: "bigint", nullable: true),
                    HighRows = table.Column<long>(type: "bigint", nullable: true),
                    FreshnessBreach = table.Column<bool>(type: "boolean", nullable: false),
                    VolumeBreach = table.Column<bool>(type: "boolean", nullable: false),
                    Error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataMonitorChecks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DataMonitorIncidents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    MonitorId = table.Column<long>(type: "bigint", nullable: false),
                    TableKey = table.Column<string>(type: "text", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    OpenedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Breaches = table.Column<int>(type: "integer", nullable: false),
                    Detail = table.Column<string>(type: "text", nullable: true),
                    SnoozedUntil = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Notices = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataMonitorIncidents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DataMonitors",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    TableKey = table.Column<string>(type: "text", nullable: false),
                    ConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    OwnerId = table.Column<long>(type: "bigint", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    FreshnessOn = table.Column<bool>(type: "boolean", nullable: false),
                    FreshnessColumn = table.Column<string>(type: "text", nullable: true),
                    MaxAgeMinutes = table.Column<int>(type: "integer", nullable: false),
                    VolumeOn = table.Column<bool>(type: "boolean", nullable: false),
                    VolumeMode = table.Column<string>(type: "text", nullable: false),
                    MinRows = table.Column<long>(type: "bigint", nullable: true),
                    MaxRows = table.Column<long>(type: "bigint", nullable: true),
                    ScheduleMinutes = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LastCheckedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataMonitors", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DataMonitorChecks_MonitorId_CheckedAt",
                table: "DataMonitorChecks",
                columns: new[] { "MonitorId", "CheckedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DataMonitorIncidents_CompanyId_TableKey_Status",
                table: "DataMonitorIncidents",
                columns: new[] { "CompanyId", "TableKey", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_DataMonitorIncidents_MonitorId_Kind_Status",
                table: "DataMonitorIncidents",
                columns: new[] { "MonitorId", "Kind", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_DataMonitors_CompanyId_TableKey",
                table: "DataMonitors",
                columns: new[] { "CompanyId", "TableKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DataMonitorChecks");

            migrationBuilder.DropTable(
                name: "DataMonitorIncidents");

            migrationBuilder.DropTable(
                name: "DataMonitors");
        }
    }
}
