using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class DropHardcodedOwnerDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 20250522093850_ownerIdAdded gave these columns a database default of 16 (one real user): anything created
            // without an owner became that user's, in every company. The model has no default; drop the leftovers.
            migrationBuilder.Sql(@"ALTER TABLE ""Users"" ALTER COLUMN ""OwnerId"" DROP DEFAULT;");
            migrationBuilder.Sql(@"ALTER TABLE ""Roles"" ALTER COLUMN ""OwnerId"" DROP DEFAULT;");
            migrationBuilder.Sql(@"ALTER TABLE ""Connections"" ALTER COLUMN ""OwnerId"" DROP DEFAULT;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
