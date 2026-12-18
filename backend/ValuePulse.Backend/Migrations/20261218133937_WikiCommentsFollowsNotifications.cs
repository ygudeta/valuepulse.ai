using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ValuePulse.Backend.API.Migrations
{
    /// <inheritdoc />
    public partial class WikiCommentsFollowsNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AgentMemories",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    AgentUserId = table.Column<long>(type: "bigint", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    Type = table.Column<string>(type: "text", nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false),
                    Tags = table.Column<string>(type: "text", nullable: false),
                    LinksJson = table.Column<string>(type: "text", nullable: false),
                    SourceTask = table.Column<string>(type: "text", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedBy = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedBy = table.Column<long>(type: "bigint", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    EditedByPersonId = table.Column<long>(type: "bigint", nullable: true),
                    EditedByPersonAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    SuggestionJson = table.Column<string>(type: "text", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    LastUsedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    NeedsChecking = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentMemories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AgentMemoryReads",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    AgentUserId = table.Column<long>(type: "bigint", nullable: false),
                    Task = table.Column<string>(type: "text", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Matched = table.Column<int>(type: "integer", nullable: false),
                    ItemsJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentMemoryReads", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CodeMapAccess",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CodeMapId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: true),
                    TeamKey = table.Column<string>(type: "text", nullable: true),
                    Role = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CodeMapAccess", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CodeMapPages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CodeMapId = table.Column<long>(type: "bigint", nullable: false),
                    Key = table.Column<string>(type: "text", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    WikiPageId = table.Column<long>(type: "bigint", nullable: false),
                    SourcesHash = table.Column<string>(type: "text", nullable: false),
                    SourcesJson = table.Column<string>(type: "text", nullable: false),
                    GeneratedHtml = table.Column<string>(type: "text", nullable: false),
                    WrittenHtml = table.Column<string>(type: "text", nullable: false),
                    SuggestionHtml = table.Column<string>(type: "text", nullable: true),
                    Commit = table.Column<string>(type: "text", nullable: true),
                    DiagramSvg = table.Column<string>(type: "text", nullable: true),
                    DiagramSource = table.Column<string>(type: "text", nullable: true),
                    DiagramDescription = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CodeMapPages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CodeMapRefreshes",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CodeMapId = table.Column<long>(type: "bigint", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    FromCommit = table.Column<string>(type: "text", nullable: true),
                    ToCommit = table.Column<string>(type: "text", nullable: true),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Error = table.Column<string>(type: "text", nullable: true),
                    Trigger = table.Column<string>(type: "text", nullable: false),
                    ChangesJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CodeMapRefreshes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CodeMaps",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    RepoUrl = table.Column<string>(type: "text", nullable: false),
                    Branch = table.Column<string>(type: "text", nullable: false),
                    TokenProtected = table.Column<string>(type: "text", nullable: true),
                    CreatedBy = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    WikiSpaceId = table.Column<long>(type: "bigint", nullable: true),
                    LastCommit = table.Column<string>(type: "text", nullable: true),
                    FilesJson = table.Column<string>(type: "text", nullable: false),
                    LastCheckedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Error = table.Column<string>(type: "text", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CodeMaps", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WikiCommentReactions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    CommentId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Emoji = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WikiCommentReactions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WikiComments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    PageId = table.Column<long>(type: "bigint", nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                    AuthorId = table.Column<long>(type: "bigint", nullable: false),
                    Text = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    Mentions = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    Quote = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: true),
                    Prefix = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    Suffix = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    Offset = table.Column<int>(type: "integer", nullable: true),
                    Resolved = table.Column<bool>(type: "boolean", nullable: false),
                    ResolvedBy = table.Column<long>(type: "bigint", nullable: true),
                    ResolvedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    EditedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    DeletedBy = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WikiComments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WikiFollows",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    PageId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Following = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WikiFollows", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WikiNotifications",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    PageId = table.Column<long>(type: "bigint", nullable: false),
                    ThreadId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorId = table.Column<long>(type: "bigint", nullable: true),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Count = table.Column<int>(type: "integer", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ReadAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WikiNotifications", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AgentMemories_CompanyId_AgentUserId",
                table: "AgentMemories",
                columns: new[] { "CompanyId", "AgentUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentMemoryReads_CompanyId_AgentUserId",
                table: "AgentMemoryReads",
                columns: new[] { "CompanyId", "AgentUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_CodeMapAccess_CodeMapId",
                table: "CodeMapAccess",
                column: "CodeMapId");

            migrationBuilder.CreateIndex(
                name: "IX_CodeMapPages_CodeMapId",
                table: "CodeMapPages",
                column: "CodeMapId");

            migrationBuilder.CreateIndex(
                name: "IX_CodeMapPages_WikiPageId",
                table: "CodeMapPages",
                column: "WikiPageId");

            migrationBuilder.CreateIndex(
                name: "IX_CodeMapRefreshes_CodeMapId",
                table: "CodeMapRefreshes",
                column: "CodeMapId");

            migrationBuilder.CreateIndex(
                name: "IX_CodeMaps_CompanyId",
                table: "CodeMaps",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_CodeMaps_WikiSpaceId",
                table: "CodeMaps",
                column: "WikiSpaceId");

            migrationBuilder.CreateIndex(
                name: "IX_WikiCommentReactions_CommentId_UserId_Emoji",
                table: "WikiCommentReactions",
                columns: new[] { "CommentId", "UserId", "Emoji" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WikiComments_PageId_ParentId",
                table: "WikiComments",
                columns: new[] { "PageId", "ParentId" });

            migrationBuilder.CreateIndex(
                name: "IX_WikiFollows_PageId_UserId",
                table: "WikiFollows",
                columns: new[] { "PageId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WikiNotifications_UserId_ReadAt",
                table: "WikiNotifications",
                columns: new[] { "UserId", "ReadAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AgentMemories");

            migrationBuilder.DropTable(
                name: "AgentMemoryReads");

            migrationBuilder.DropTable(
                name: "CodeMapAccess");

            migrationBuilder.DropTable(
                name: "CodeMapPages");

            migrationBuilder.DropTable(
                name: "CodeMapRefreshes");

            migrationBuilder.DropTable(
                name: "CodeMaps");

            migrationBuilder.DropTable(
                name: "WikiCommentReactions");

            migrationBuilder.DropTable(
                name: "WikiComments");

            migrationBuilder.DropTable(
                name: "WikiFollows");

            migrationBuilder.DropTable(
                name: "WikiNotifications");
        }
    }
}
