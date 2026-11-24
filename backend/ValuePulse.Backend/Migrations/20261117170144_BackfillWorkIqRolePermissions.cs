using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class BackfillWorkIqRolePermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing roles keep what WorkIQ allowed before permissions existed: company admins everything, everyone
            // else everything except organization templates and storage (those were admin-only). Admins tighten on the Roles page.
            migrationBuilder.Sql(@"
UPDATE ""Roles"" SET ""Scopes"" = ""Scopes"" || jsonb_build_object('workiq',
    CASE WHEN COALESCE(""Scopes""->'company', '[]'::jsonb) ? 'companyUpdate'
         THEN '[""workiqAccess"",""workiqFileCreate"",""workiqFileUpload"",""workiqFileShare"",""workiqPublicLink"",""workiqAIAssist"",""workiqWikiSpaceCreate"",""workiqComputerSync"",""workiqTemplateManage"",""workiqStorageManage""]'::jsonb
         ELSE '[""workiqAccess"",""workiqFileCreate"",""workiqFileUpload"",""workiqFileShare"",""workiqPublicLink"",""workiqAIAssist"",""workiqWikiSpaceCreate"",""workiqComputerSync""]'::jsonb END)
WHERE ""Scopes"" IS NOT NULL AND NOT (""Scopes"" ? 'workiq');");


        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"UPDATE ""Roles"" SET ""Scopes"" = ""Scopes"" - 'workiq' WHERE ""Scopes"" ? 'workiq';");


        }
    }
}
