using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class DataAccessRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AccessLevel",
                table: "Workflows",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GrantId",
                table: "Workflows",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RequestedDays",
                table: "Workflows",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Type",
                table: "Workflows",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "product");

            migrationBuilder.AddColumn<long>(
                name: "RequestId",
                table: "ResourceGrants",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "ResourceGrants",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AccessLevel",
                table: "Workflows");

            migrationBuilder.DropColumn(
                name: "GrantId",
                table: "Workflows");

            migrationBuilder.DropColumn(
                name: "RequestedDays",
                table: "Workflows");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "Workflows");

            migrationBuilder.DropColumn(
                name: "RequestId",
                table: "ResourceGrants");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "ResourceGrants");
        }
    }
}
