using System.Security.Claims;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Shared;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Profile pictures for integrations: the byte-level validation (PNG/JPEG only, 256 KB) and the controller's permission,
/// scoping and removal rules. In-memory database; no blob storage is configured, so uploads that pass validation are not
/// exercised here (they are shown in the recording).
/// </summary>
public class IntegrationAvatarTests
{
    private static byte[] Png(int total = 64)
    {
        var b = new byte[total];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(b, 0);
        return b;
    }
    private static byte[] Jpeg(int total = 64)
    {
        var b = new byte[total];
        new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }.CopyTo(b, 0);
        return b;
    }
    private static string B64(byte[] b) => Convert.ToBase64String(b);

    // ---- validation (A2, A3, A4)

    [Fact]
    public void Accepts_png_and_jpeg_including_data_urls()
    {
        AvatarImage.Validate(B64(Png())).Problem.Should().BeNull();
        AvatarImage.Validate(B64(Jpeg())).Problem.Should().BeNull();
        AvatarImage.Validate("data:image/png;base64," + B64(Png())).Bytes.Should().NotBeNull();
    }

    [Fact]
    public void Accepts_exactly_256_KB_and_rejects_one_byte_more()
    {
        AvatarImage.Validate(B64(Png(256 * 1024))).Problem.Should().BeNull();
        AvatarImage.Validate(B64(Png(256 * 1024 + 1))).Problem.Should().Contain("too large");
    }

    [Fact]
    public void Rejects_svg_even_when_it_claims_to_be_a_png()
    {
        var svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>");
        AvatarImage.Validate("data:image/png;base64," + B64(svg)).Bytes.Should().BeNull();
        AvatarImage.Validate(B64(svg)).Problem.Should().Contain("PNG and JPEG");
    }

    [Theory]
    [InlineData("GIF89a" + "xxxxxxxxxxxx")]
    [InlineData("RIFF....WEBPVP8 ")]
    [InlineData("<html><body>hi</body></html>")]
    [InlineData("not an image")]
    public void Rejects_gif_webp_html_and_text(string content) =>
        AvatarImage.Validate(B64(Encoding.ASCII.GetBytes(content))).Bytes.Should().BeNull();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("%%% not base64 %%%")]
    public void Rejects_empty_and_undecodable_input(string? input) =>
        AvatarImage.Validate(input).Bytes.Should().BeNull();

    // ---- controller (A5, A6, A7, A12-style scoping)

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId { get; init; } = 1;
        public long CompanyId { get; init; } = 10;
        public long RoleId { get; init; } = 1;
    }

    private static (IntegrationsController c, AppDbContext db) Make(bool canUpdateRoles)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var audit = new AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
        var c = new IntegrationsController(db, null!, new Ctx(), audit);
        var claims = canUpdateRoles ? new[] { new Claim("scope", "roles:roleUpdate") } : Array.Empty<Claim>();
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } };
        return (c, db);
    }

    private static async Task<long> AddAsync(AppDbContext db, long id, long company = 10, string kind = "service", string status = "active", string? image = "user_old.png")
    {
        if (!await db.Roles.AnyAsync(r => r.Id == 1)) db.Roles.Add(new RoleDB { Id = 1, CompanyId = company, Name = "Agent role", Status = "active", Note = "", Scopes = new Dictionary<string, List<string>>() });
        db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = company, Name = "Agent " + id, Email = $"a{id}@factory-test.local", Status = status, Kind = kind, Image = image });
        if (kind == "service") db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = id, CompanyId = company, ClientId = "c" + id });
        await db.SaveChangesAsync();
        return id;
    }

    private static string Image(AppDbContext db, long id) => db.Users.AsNoTracking().First(u => u.Id == id).Image ?? "(none)";

    [Fact]
    public async Task Without_role_update_permission_put_and_delete_are_403_and_nothing_changes()
    {
        var (c, db) = Make(canUpdateRoles: false);
        var id = await AddAsync(db, 5);
        var put = await c.SetAvatar(id, new IntegrationsController.AvatarPayload(B64(Png())));
        var del = await c.RemoveAvatar(id);
        (put as ObjectResult)!.StatusCode.Should().Be(403);
        (del as ObjectResult)!.StatusCode.Should().Be(403);
        Image(db, id).Should().Be("user_old.png");
    }

    [Fact]
    public async Task Other_company_a_person_and_a_deleted_integration_are_404()
    {
        var (c, db) = Make(canUpdateRoles: true);
        var other = await AddAsync(db, 6, company: 99);
        var person = await AddAsync(db, 7, kind: "person");
        var gone = await AddAsync(db, 8, status: "deleted");
        foreach (var id in new[] { other, person, gone })
        {
            (await c.SetAvatar(id, new IntegrationsController.AvatarPayload(B64(Png())))).Should().BeOfType<NotFoundResult>($"PUT {id}");
            (await c.RemoveAvatar(id)).Should().BeOfType<NotFoundResult>($"DELETE {id}");
            Image(db, id).Should().Be("user_old.png");
        }
    }

    [Fact]
    public async Task Invalid_pictures_are_400_and_the_stored_picture_is_untouched()
    {
        var (c, db) = Make(canUpdateRoles: true);
        var id = await AddAsync(db, 9);
        foreach (var bad in new[] { B64(Encoding.UTF8.GetBytes("<svg/>")), B64(Png(256 * 1024 + 1)), "", null })
            (await c.SetAvatar(id, new IntegrationsController.AvatarPayload(bad))).Should().BeOfType<BadRequestObjectResult>();
        (await c.SetAvatar(id, null)).Should().BeOfType<BadRequestObjectResult>();
        Image(db, id).Should().Be("user_old.png");
    }

    // ---- with a fake blob store: PUT 200, old picture deleted, audit events (A2, A8, A9)

    private sealed class FakeBlob : AzureBlobStorage
    {
        public List<string> Uploaded { get; } = new();
        public List<string> Deleted { get; } = new();
        public bool FailUpload { get; set; }
        public override Task<string> UploadBlobFromBase64Async(string base64String, string FinalFileName, string containerName)
        {
            if (FailUpload) throw new InvalidOperationException("storage down");
            Uploaded.Add(FinalFileName);
            return Task.FromResult("https://blob.test/" + FinalFileName);
        }
        public override void DeleteBlob(string FileName, string ContainerName) => Deleted.Add(FileName);
    }

    // the real log inserts with raw SQL (not available on the in-memory database), so the test records what is asked of it
    private sealed class RecordingAudit : AccessEventLog
    {
        public RecordingAudit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public List<(string Kind, string ResourceId, long? UserId, string Action, bool Allowed)> Events { get; } = new();
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            Events.Add((kind, resourceId, userId, action, allowed));
            return Task.CompletedTask;
        }
    }

    private static (IntegrationsController c, AppDbContext db, FakeBlob blob, RecordingAudit audit) MakeWithBlob()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var audit = new RecordingAudit(db);
        var blob = new FakeBlob();
        var c = new IntegrationsController(db, null!, new Ctx(), audit, blob);
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "roles:roleUpdate") }, "test")) } };
        return (c, db, blob, audit);
    }

    [Fact]
    public async Task Put_with_a_jpeg_is_200_stores_a_server_made_png_name_and_deletes_the_old_picture()
    {
        var (c, db, blob, audit) = MakeWithBlob();
        var id = await AddAsync(db, 20);
        var res = await c.SetAvatar(id, new IntegrationsController.AvatarPayload(B64(Jpeg())));
        res.Should().BeOfType<OkObjectResult>();
        blob.Uploaded.Should().ContainSingle().Which.Should().MatchRegex(@"^user_20_[0-9a-f]{8}\.png$");
        Image(db, id).Should().Be(blob.Uploaded[0]);
        blob.Deleted.Should().Equal("user_old.png");
        audit.Events.Should().ContainSingle().Which.Should().Be(("ServicePrincipal", "20", 1L, "sp.avatar.set", true));
    }

    [Fact]
    public async Task Put_on_an_integration_with_no_picture_deletes_nothing()
    {
        var (c, db, blob, _) = MakeWithBlob();
        var id = await AddAsync(db, 21, image: null);
        (await c.SetAvatar(id, new IntegrationsController.AvatarPayload(B64(Png())))).Should().BeOfType<OkObjectResult>();
        blob.Deleted.Should().BeEmpty();
    }

    [Fact]
    public async Task A_failed_upload_is_400_and_keeps_the_old_picture_and_deletes_nothing()
    {
        var (c, db, blob, audit) = MakeWithBlob();
        blob.FailUpload = true;
        var id = await AddAsync(db, 22);
        (await c.SetAvatar(id, new IntegrationsController.AvatarPayload(B64(Png())))).Should().BeOfType<BadRequestObjectResult>();
        Image(db, id).Should().Be("user_old.png");
        blob.Deleted.Should().BeEmpty();
        audit.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task Delete_removes_the_stored_file_and_writes_an_audit_event_and_refusals_write_none()
    {
        var (c, db, blob, audit) = MakeWithBlob();
        var id = await AddAsync(db, 23);
        (await c.RemoveAvatar(id)).Should().BeOfType<OkObjectResult>();
        blob.Deleted.Should().Equal("user_old.png");
        audit.Events.Should().ContainSingle().Which.Should().Be(("ServicePrincipal", "23", 1L, "sp.avatar.remove", true));
        (await c.SetAvatar(id, new IntegrationsController.AvatarPayload(""))).Should().BeOfType<BadRequestObjectResult>();
        (await c.RemoveAvatar(9999)).Should().BeOfType<NotFoundResult>();
        audit.Events.Should().HaveCount(1);
    }

    [Fact]
    public async Task Delete_clears_the_picture()
    {
        var (c, db) = Make(canUpdateRoles: true);
        var id = await AddAsync(db, 11);
        var res = await c.RemoveAvatar(id);
        res.Should().BeOfType<OkObjectResult>();
        Image(db, id).Should().Be("(none)");
        res.As<OkObjectResult>().Value!.GetType().GetProperty("image")!.GetValue(res.As<OkObjectResult>().Value).Should().BeNull();
    }
}
