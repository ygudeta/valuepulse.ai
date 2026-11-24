using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class productUpdatedWithRepoID : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RepositoryId",
                table: "Products",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RepositoryId",
                table: "Products");
        }
    }
}
