using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// S12232: the audit log search term is matched literally (%, _ and \ are not wildcards), in the list and the CSV.
/// Runs the real controller against a scratch database on the local Postgres (FACTORY_TEST_PG_* env vars,
/// default 127.0.0.1:5433 postgres/postgres); the database is dropped at the end.
/// </summary>
public sealed class AuditLogSearchLikeEscapeTests : IAsyncLifetime
{
    private const long Company = 10, Person = 1;

    private sealed class Me : ICurrentUserContext
    {
        public long UserId => Person;
        public long CompanyId => Company;
        public long RoleId => 1;
    }

    private static string Part(string name, string fallback) => Environment.GetEnvironmentVariable($"FACTORY_TEST_PG_{name}") ?? fallback;
    private static string Conn(string db) =>
        $"Host={Part("HOST", "127.0.0.1")};Port={Part("PORT", "5433")};Username={Part("USER", "postgres")};Password={Part("PASSWORD", "postgres")};Database={db};Timeout=5";

    private readonly string _database = "factory_test_auditlike_" + Guid.NewGuid().ToString("N");

    private AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(Conn(_database)).Options);

    public async Task InitializeAsync()
    {
        await using (var admin = new NpgsqlConnection(Conn("postgres")))
        {
            await admin.OpenAsync();
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", admin);
            await cmd.ExecuteNonQueryAsync();
        }
        await using var db = NewDb();
        await db.Database.EnsureCreatedAsync();
        void Add(string action, string resource, string? detail, string? ip = null) =>
            db.AccessEvents.Add(new AccessEventDb { CompanyId = Company, ResourceKind = "Product", ResourceId = resource, Action = action, Allowed = true, Detail = detail, Ip = ip, Channel = "ui" });
        Add("product.read", "1", "factory-test a_b");
        Add("product.read", "2", "factory-test axb");
        Add("product.read", "3", "factory-test 50% off");
        Add("product.read", "4", "factory-test 50x off");
        Add("product.read", "5", @"factory-test a\b");
        Add("product.read", "6", "factory-test plain Login");
        Add("grant_create", "7", null);
        Add("login", "8", "factory-test 100 on", "10.0.0.5");
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(Conn("postgres"));
        await admin.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", admin);
        await cmd.ExecuteNonQueryAsync();
    }

    private AuditLogController Controller(AppDbContext db)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(o => o.AddPolicy("BackofficeAdmin", p => p.RequireClaim("backoffice")));
        services.AddScoped<AccessEventLog>(_ => null!);
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "roles:roleUpdate") }, "test"));
        return new AuditLogController(db, new Me(), null!, new ConfigurationBuilder().Build())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user, RequestServices = services.BuildServiceProvider() } },
        };
    }

    private static AuditLogController.Filter Q(string q) => new(null, null, null, null, null, null, null, q, Limit: 200);

    private async Task<List<string>> ListAsync(string q)
    {
        await using var db = NewDb();
        var ok = (await Controller(db).List(Q(q), default)).Should().BeOfType<OkObjectResult>().Subject;
        var json = JsonSerializer.SerializeToElement(ok.Value);
        var ids = json.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("resourceId").GetString()!).OrderBy(x => x).ToList();
        json.GetProperty("total").GetInt32().Should().Be(ids.Count);
        return ids;
    }

    /// <summary>The CSV endpoint also writes an export event through AccessEventLog; a real one is wired up here.</summary>
    private async Task<List<string>> CsvAsync(string q)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(Conn(_database)));
        services.AddScoped<AccessEventLog>();
        services.AddAuthorization(o => o.AddPolicy("BackofficeAdmin", p => p.RequireClaim("backoffice")));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var controller = Controller(db);
        controller.ControllerContext.HttpContext.RequestServices = scope.ServiceProvider;
        var file = (await controller.Csv(Q(q), default)).Should().BeOfType<FileContentResult>().Subject;
        var text = Encoding.UTF8.GetString(file.FileContents).TrimStart('﻿');
        // resource_id is the 8th column; read it with a small CSV reader (cells are quoted)
        var ids = new List<string>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            var cells = new List<string>();
            var sb = new StringBuilder();
            var quoted = false;
            for (var i = 0; i < line.Length; i++)
            {
                var ch = line[i];
                if (quoted && ch == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (ch == '"') quoted = !quoted;
                else if (ch == ',' && !quoted) { cells.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(ch);
            }
            cells.Add(sb.ToString());
            ids.Add(cells[7]);
        }
        return ids.OrderBy(x => x).ToList();
    }

    [Fact]
    public async Task Underscore_term_matches_only_a_literal_underscore()
    {
        (await ListAsync("a_b")).Should().Equal("1");
        (await ListAsync("_")).Should().Equal("1", "7");
    }

    [Fact]
    public async Task Percent_term_matches_only_a_literal_percent()
    {
        (await ListAsync("50%")).Should().Equal("3");
        (await ListAsync("%")).Should().Equal("3");
    }

    [Fact]
    public async Task Backslash_term_matches_a_literal_backslash()
    {
        (await ListAsync(@"a\b")).Should().Equal("5");
    }

    [Fact]
    public async Task Plain_terms_stay_case_insensitive_contains_matches_over_action_detail_and_ip()
    {
        (await ListAsync("  login ")).Should().Equal("6", "8");
        (await ListAsync("10.0")).Should().Equal("8");
    }

    [Fact]
    public async Task Term_combined_with_other_filters_narrows_and_the_count_agrees()
    {
        await using var db = NewDb();
        var denied = (await Controller(db).List(new(null, null, null, null, null, null, "denied", "_", Limit: 200), default)).Should().BeOfType<OkObjectResult>().Subject;
        JsonSerializer.SerializeToElement(denied.Value).GetProperty("total").GetInt32().Should().Be(0);
        var ui = (await Controller(db).List(new(null, null, null, "ui", null, null, "allowed", "a_b", Limit: 1), default)).Should().BeOfType<OkObjectResult>().Subject;
        var json = JsonSerializer.SerializeToElement(ui.Value);
        json.GetProperty("total").GetInt32().Should().Be(1);
        json.GetProperty("events").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Csv_with_the_same_term_has_exactly_the_matching_events()
    {
        (await CsvAsync("a_b")).Should().Equal("1");
        (await CsvAsync("50%")).Should().Equal("3");
        (await CsvAsync("_")).Should().Equal("1", "7");
    }
}
