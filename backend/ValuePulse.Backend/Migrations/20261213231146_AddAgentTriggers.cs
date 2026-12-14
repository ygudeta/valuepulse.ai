using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class AddAgentTriggers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AgentEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    AgentId = table.Column<long>(type: "bigint", nullable: false),
                    Source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    RequesterId = table.Column<long>(type: "bigint", nullable: true),
                    RequesterName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Payload = table.Column<string>(type: "text", nullable: true),
                    Link = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RefKind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    RefId = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    RefParent = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Expiries = table.Column<int>(type: "integer", nullable: false),
                    LeaseUntil = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    FirstClaimedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ClaimedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ChainId = table.Column<Guid>(type: "uuid", nullable: false),
                    Step = table.Column<int>(type: "integer", nullable: false),
                    ParentEventId = table.Column<long>(type: "bigint", nullable: true),
                    Reply = table.Column<string>(type: "text", nullable: true),
                    ReplyLink = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DeliveryId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    BodyHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SourceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AgentProfiles",
                columns: table => new
                {
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    Paused = table.Column<bool>(type: "boolean", nullable: false),
                    RatePerHour = table.Column<int>(type: "integer", nullable: false),
                    MentionOn = table.Column<bool>(type: "boolean", nullable: false),
                    EmailOn = table.Column<bool>(type: "boolean", nullable: false),
                    InviteOn = table.Column<bool>(type: "boolean", nullable: false),
                    AssignOn = table.Column<bool>(type: "boolean", nullable: false),
                    ScheduleOn = table.Column<bool>(type: "boolean", nullable: false),
                    WebhookOn = table.Column<bool>(type: "boolean", nullable: false),
                    Cron = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    TimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    NextRunAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    WebhookKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    WebhookSecret = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentProfiles", x => x.UserId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AgentEvents_AgentId_BodyHash",
                table: "AgentEvents",
                columns: new[] { "AgentId", "BodyHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentEvents_AgentId_Source_DeliveryId",
                table: "AgentEvents",
                columns: new[] { "AgentId", "Source", "DeliveryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentEvents_AgentId_State",
                table: "AgentEvents",
                columns: new[] { "AgentId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentEvents_CompanyId_RefKind_RefId",
                table: "AgentEvents",
                columns: new[] { "CompanyId", "RefKind", "RefId" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentProfiles_WebhookKey",
                table: "AgentProfiles",
                column: "WebhookKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AgentEvents");

            migrationBuilder.DropTable(
                name: "AgentProfiles");
        }
    }
}
