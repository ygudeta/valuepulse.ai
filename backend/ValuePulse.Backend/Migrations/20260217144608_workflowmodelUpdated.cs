using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class workflowmodelUpdated : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Manually cast Roi from text to jsonb using SQL
            migrationBuilder.Sql("ALTER TABLE \"Workflows\" ALTER COLUMN \"Roi\" TYPE jsonb USING \"Roi\"::jsonb;");

            // 2. Update metadata for Roi (EF Core's part)
            migrationBuilder.AlterColumn<string>(
                name: "Roi",
                table: "Workflows",
                type: "jsonb",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            // 3. Add Saving (Since it is new, no cast is needed)
            migrationBuilder.AddColumn<string>(
                name: "Saving",
                table: "Workflows",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 1. Drop the new column
            migrationBuilder.DropColumn(
                name: "Saving",
                table: "Workflows");

            // 2. Manually cast Roi from jsonb back to text using SQL
            migrationBuilder.Sql("ALTER TABLE \"Workflows\" ALTER COLUMN \"Roi\" TYPE text USING \"Roi\"::text;");

            // 3. Revert metadata for Roi
            migrationBuilder.AlterColumn<string>(
                name: "Roi",
                table: "Workflows",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "jsonb",
                oldNullable: true);
        }
    }
}
