using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Four-eyes review for semantics and glossary certification (OssieSemanticsService.CertifyAsync and
/// ProductsController.CertifyGlossary both use <see cref="OssieSemanticsService.AuthorMustAskAnotherAsync"/>):
/// the author of a version can't certify it while another active person may certify products; a lone certifier can.
/// In-memory database, no services.
/// </summary>
public class FourEyesCertificationTests
{
    private const long Co = 1, OtherCo = 2;
    private const long Certifier = 10, Viewer = 11, OtherCoCertifier = 12;
    private const long Author = 100, Colleague = 101, Bot = 102, Support = 103, Former = 104, Reader = 105, Outsider = 106;

    private static AppDbContext NewDb()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Roles.Add(Role(Certifier, Co, "Data steward", "productsList", "productDetailsRead", "productCertify"));
        db.Roles.Add(Role(Viewer, Co, "Viewer", "productsList", "productDetailsRead", "productQuery"));
        db.Roles.Add(Role(OtherCoCertifier, OtherCo, "Steward elsewhere", "productCertify"));
        db.Users.Add(User(Author, Co, Certifier));
        db.SaveChanges();
        return db;
    }

    private static RoleDB Role(long id, long company, string name, params string[] productKeys) => new()
    {
        Id = id, CompanyId = company, Name = name, Status = "active", Note = "",
        Scopes = new Dictionary<string, List<string>> { ["products"] = productKeys.ToList() },
    };

    private static UserDB User(long id, long company, long role, string status = "active", string kind = "person") => new()
    {
        Id = id, CompanyId = company, RoleId = role, Status = status, Kind = kind,
        Name = $"User {id}", Email = $"user{id}@example.test",
    };

    private static Task<bool> Blocked(AppDbContext db, long certifier, bool isAuthor) =>
        OssieSemanticsService.AuthorMustAskAnotherAsync(db, Co, certifier, isAuthor, CancellationToken.None);

    [Fact]
    public async Task Author_cannot_certify_own_version_when_another_certifier_exists()
    {
        var db = NewDb();
        db.Users.Add(User(Colleague, Co, Certifier));
        db.SaveChanges();

        (await Blocked(db, Author, isAuthor: true)).Should().BeTrue();
        // the colleague (not the author) certifies it
        (await Blocked(db, Colleague, isAuthor: false)).Should().BeFalse();
    }

    [Fact]
    public async Task Author_who_is_the_only_certifier_may_certify()
    {
        var db = NewDb();
        db.Users.Add(User(Reader, Co, Viewer)); // a colleague whose role can't certify
        db.SaveChanges();

        (await Blocked(db, Author, isAuthor: true)).Should().BeFalse();
        (await OssieSemanticsService.AnotherCertifierExistsAsync(db, Co, Author, CancellationToken.None)).Should().BeFalse();
    }

    [Theory]
    [InlineData("active", "service")]  // integration/service accounts don't review
    [InlineData("active", "support")]  // nor the provider's support account
    [InlineData("inactive", "person")] // nor a deactivated person
    public async Task Service_support_and_inactive_accounts_do_not_count_as_another_certifier(string status, string kind)
    {
        var db = NewDb();
        db.Users.Add(User(kind == "service" ? Bot : kind == "support" ? Support : Former, Co, Certifier, status, kind));
        db.SaveChanges();

        (await Blocked(db, Author, isAuthor: true)).Should().BeFalse();
    }

    [Fact]
    public async Task Certifiers_in_another_company_do_not_count()
    {
        var db = NewDb();
        db.Users.Add(User(Outsider, OtherCo, OtherCoCertifier));
        db.SaveChanges();

        (await Blocked(db, Author, isAuthor: true)).Should().BeFalse();
    }

    [Fact]
    public async Task Someone_who_did_not_write_the_version_is_never_blocked()
    {
        var db = NewDb();
        db.Users.Add(User(Colleague, Co, Certifier));
        db.SaveChanges();

        (await Blocked(db, Author, isAuthor: false)).Should().BeFalse();
    }
}
