using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class productKitUpdated : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RepositoryJson",
                table: "Products");

            migrationBuilder.RenameColumn(
                name: "Type",
                table: "Products",
                newName: "Kit");

            migrationBuilder.AddColumn<List<long>>(
                name: "Assets",
                table: "Products",
                type: "bigint[]",
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "Repositories",
                table: "Products",
                type: "text[]",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Assets",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "Repositories",
                table: "Products");

            migrationBuilder.RenameColumn(
                name: "Kit",
                table: "Products",
                newName: "Type");

            migrationBuilder.AddColumn<string>(
                name: "RepositoryJson",
                table: "Products",
                type: "jsonb",
                nullable: false,
                defaultValue: "");
        }
    }
}
