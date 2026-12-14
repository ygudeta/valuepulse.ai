using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class AgentVoiceProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Idempotent: before this migration, VoiceService created the table at first use, so it may already exist
            // (with PostgreSQL's default key name). Same columns and index as the model; the key is renamed to EF's name.
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS "AgentVoiceProfiles" (
                  "UserId" bigint NOT NULL, "CompanyId" bigint NOT NULL, "Engine" text NOT NULL, "Voice" text NULL,
                  "Description" text NULL, "Accent" text NOT NULL, "Speed" double precision NOT NULL, "HasReference" boolean NOT NULL,
                  "UpdatedBy" bigint NOT NULL, "UpdatedAt" timestamp without time zone NOT NULL,
                  CONSTRAINT "PK_AgentVoiceProfiles" PRIMARY KEY ("UserId"));
                CREATE INDEX IF NOT EXISTS "IX_AgentVoiceProfiles_CompanyId" ON "AgentVoiceProfiles" ("CompanyId");
                DO $$ BEGIN
                  IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'AgentVoiceProfiles_pkey') THEN
                    ALTER TABLE "AgentVoiceProfiles" RENAME CONSTRAINT "AgentVoiceProfiles_pkey" TO "PK_AgentVoiceProfiles";
                  END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AgentVoiceProfiles");
        }
    }
}
