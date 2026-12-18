# Ruling: the vault needs a database migration the builder may not add

**What.** The approved spec needs three new tables (`VaultSecrets`, `VaultGrants`, `VaultRequests`). The builder's edit
guard blocks adding files under `backend/ValuePulse.Backend/Migrations/`, so this branch has the model but **no
migration**. No existing migration or table changes.

**Why it matters.** Until the migration is added, every vault call fails on a real database, the Secrets page cannot
load and the after-recording cannot pass. `list_secrets` and `request_secret_access` fail too. Do not merge without it.
The in-memory tests do not show this.

**Cost if wrong.** New tables only; rolling back drops them and the stored secrets with them.

**Status 2026-12-13.** Review round 1 still blocks on this. No approval to add the migration has been given in the ticket
chat, so the branch still has none. The approved spec lists the migration under "Owner approval needed"; approving the
spec was not read as approving the migration file.

**Owner decision.** Preferred: in `backend/ValuePulse.Backend` run `dotnet ef migrations add AddCredentialVault` (this
also updates the model snapshot), check that it creates only the three `Vault*` tables and their indexes, and commit it
to this branch. Or allow the builder to do that. The code below is only a preview of the expected tables: it was written
by hand, has never been compiled or applied, and does not update the snapshot.

```csharp
using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ValuePulse.Backend.Repository;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20261213090000_AddCredentialVault")]
    public partial class AddCredentialVault : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "VaultSecrets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    OwnerUserId = table.Column<long>(type: "bigint", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Ciphertext = table.Column<string>(type: "text", nullable: true),
                    CreatedBy = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RotatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RevokedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table => table.PrimaryKey("PK_VaultSecrets", x => x.Id));

            migrationBuilder.CreateTable(
                name: "VaultGrants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    SecretId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Purpose = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    StartsAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    EndsAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RevokedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    LastReadAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    LastReadVersion = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table => table.PrimaryKey("PK_VaultGrants", x => x.Id));

            migrationBuilder.CreateTable(
                name: "VaultRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    SecretId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Purpose = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Hours = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    DecidedBy = table.Column<long>(type: "bigint", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table => table.PrimaryKey("PK_VaultRequests", x => x.Id));

            migrationBuilder.CreateIndex(name: "IX_VaultSecrets_CompanyId_Name", table: "VaultSecrets", columns: new[] { "CompanyId", "Name" }, unique: true);
            migrationBuilder.CreateIndex(name: "IX_VaultGrants_SecretId_UserId", table: "VaultGrants", columns: new[] { "SecretId", "UserId" });
            migrationBuilder.CreateIndex(name: "IX_VaultGrants_CompanyId_UserId", table: "VaultGrants", columns: new[] { "CompanyId", "UserId" });
            migrationBuilder.CreateIndex(name: "IX_VaultRequests_SecretId_UserId", table: "VaultRequests", columns: new[] { "SecretId", "UserId" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "VaultRequests");
            migrationBuilder.DropTable(name: "VaultGrants");
            migrationBuilder.DropTable(name: "VaultSecrets");
        }
    }
}
```
