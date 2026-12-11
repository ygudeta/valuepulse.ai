using FluentAssertions;
using ValuePulse.Backend.API.Services.Engines;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Cross-platform joins on composable engines: which catalogs a statement names, and engine → ValuePulse table names.</summary>
public class EngineCatalogRefsTests
{
    private static readonly EngineCatalog Dbx = new() { Name = "dbx_acme_iceberg", ConnectionId = 41, Kind = "unity", Warehouse = "acme_iceberg" };
    private static readonly EngineCatalog Sf = new() { Name = "sf_valuepulse_dev_v1", ConnectionId = 42, Kind = "snowflake-horizon", Warehouse = "VALUEPULSE_DEV" };
    private static readonly EngineCatalog Bq = new() { Name = "bq_decisioniq", ConnectionId = 39, Kind = "biglake", Warehouse = "bl://projects/braided-haiku-462121-i1/catalogs/vp_decisioniq" };
    private static readonly EngineCatalog[] All = { Dbx, Sf, Bq };

    [Fact]
    public void Referenced_finds_every_catalog_in_order_of_use()
    {
        var sql = "SELECT * FROM sf_valuepulse_dev_v1.acme_sales.customers c JOIN dbx_acme_iceberg.sales.orders o ON o.customer_id = c.customer_id";
        EngineCatalogRefs.Referenced(sql, All).Select(c => c.Name).Should().Equal("sf_valuepulse_dev_v1", "dbx_acme_iceberg");
    }

    [Fact]
    public void Referenced_accepts_quotes_case_and_spaces()
    {
        EngineCatalogRefs.Referenced("select 1 from \"DBX_ACME_ICEBERG\" . \"sales\".\"orders\"", All).Should().ContainSingle().Which.Should().Be(Dbx);
        EngineCatalogRefs.Referenced("select 1 from `bq_decisioniq`.`airline_ops`.flight", All).Should().ContainSingle().Which.Should().Be(Bq);
    }

    [Fact]
    public void Referenced_ignores_strings_comments_aliases_and_longer_names()
    {
        var sql = """
            -- dbx_acme_iceberg.sales.orders in a comment
            /* sf_valuepulse_dev_v1.acme_sales.customers */
            SELECT 'bq_decisioniq.airline_ops.flight' AS s, x.dbx_acme_iceberg.y, my_dbx_acme_iceberg.sales.t
            FROM acme_iceberg.sales.orders
            """;
        EngineCatalogRefs.Referenced(sql, All).Should().BeEmpty();
    }

    [Fact]
    public void Cross_catalog_when_several_or_another_platform()
    {
        var serving = new List<EngineCatalog> { Dbx };
        EngineCatalogRefs.IsCrossCatalog(new List<EngineCatalog>(), serving).Should().BeFalse();
        EngineCatalogRefs.IsCrossCatalog(new List<EngineCatalog> { Dbx }, serving).Should().BeFalse();
        EngineCatalogRefs.IsCrossCatalog(new List<EngineCatalog> { Sf }, serving).Should().BeTrue();
        EngineCatalogRefs.IsCrossCatalog(new List<EngineCatalog> { Dbx, Sf }, serving).Should().BeTrue();
    }

    [Theory]
    [InlineData("acme_iceberg.sales.orders", "dbx_acme_iceberg", "sales", "orders", true)]
    [InlineData("other_catalog.sales.orders", "dbx_acme_iceberg", "sales", "orders", false)]
    [InlineData("acme_iceberg.sales.customers", "dbx_acme_iceberg", "sales", "orders", false)]
    [InlineData("VALUEPULSE_DEV.ACME_SALES.CUSTOMERS", "sf_valuepulse_dev_v1", "acme_sales", "customers", true)]
    [InlineData("OTHER_DB.ACME_SALES.CUSTOMERS", "sf_valuepulse_dev_v1", "acme_sales", "customers", false)]
    [InlineData("braided-haiku-462121-i1.vp_decisioniq.airline_ops.flight", "bq_decisioniq", "airline_ops", "flight", true)]
    [InlineData("braided-haiku-462121-i1.other_catalog.airline_ops.flight", "bq_decisioniq", "airline_ops", "flight", false)]
    [InlineData("braided-haiku-462121-i1.airline_ops.flight", "bq_decisioniq", "airline_ops", "flight", false)]
    public void Engine_table_maps_to_the_registered_table(string registered, string catalog, string ns, string table, bool expected)
    {
        var c = All.Single(x => x.Name == catalog);
        EngineCatalogRefs.IsRegisteredAs(registered, c, ns, table).Should().Be(expected);
    }

    [Fact]
    public void Registered_table_gets_its_engine_name()
    {
        EngineCatalogRefs.EngineName(Dbx, "acme_iceberg.sales.orders").Should().Be(("sales", "orders"));
        EngineCatalogRefs.EngineName(Sf, "VALUEPULSE_DEV.ACME_SALES.CUSTOMERS").Should().Be(("ACME_SALES", "CUSTOMERS"));
        EngineCatalogRefs.EngineName(Bq, "braided-haiku-462121-i1.vp_decisioniq.airline_ops.flight").Should().Be(("airline_ops", "flight"));
        EngineCatalogRefs.EngineName(Dbx, "decisioniq.airline.flight").Should().BeNull();
        EngineCatalogRefs.EngineName(Bq, "braided-haiku-462121-i1.decisioniq_plans.diq_airline_decisions").Should().BeNull();
    }

    [Fact]
    public void Snowflake_names_are_upper_cased_when_unquoted()
    {
        var sql = "SELECT 'sf_valuepulse_dev_v1.acme_sales.customers' FROM sf_valuepulse_dev_v1.acme_sales.customers c JOIN dbx_acme_iceberg.sales.orders o ON 1=1 JOIN sf_valuepulse_dev_v1.\"Mixed\".\"Case\" m ON 1=1";
        EngineCatalogRefs.SnowflakeNames(sql, All).Should().Be(
            "SELECT 'sf_valuepulse_dev_v1.acme_sales.customers' FROM sf_valuepulse_dev_v1.ACME_SALES.CUSTOMERS c JOIN dbx_acme_iceberg.sales.orders o ON 1=1 JOIN sf_valuepulse_dev_v1.\"Mixed\".\"Case\" m ON 1=1");
    }

    [Fact]
    public void Same_source_key_by_workspace_account_or_project()
    {
        ConnectionDB C(long id, string platform, Action<ConnectionDB> set) { var c = new ConnectionDB { Id = id, PlatformName = platform }; set(c); return c; }
        var a = C(1, "Databricks", c => c.Resource = new() { Host = "https://adb-1.azuredatabricks.net/" });
        var b = C(37, "databricks", c => c.Resource = new() { Host = "adb-1.azuredatabricks.net" });
        var s = C(42, "Snowflake", c => c.Resource = new() { Account = "ORG-ACCT" });
        EngineCatalogRefs.SourceKey(a).Should().Be(EngineCatalogRefs.SourceKey(b));
        EngineCatalogRefs.SourceKey(a).Should().NotBe(EngineCatalogRefs.SourceKey(s));
        EngineCatalogRefs.SourceKey(C(5, "PostgreSQL", _ => { })).Should().Be("conn:5");
    }

    [Fact]
    public void Rewrite_keeps_source_names_working_for_one_source()
    {
        var sql = "SELECT * FROM acme_iceberg.sales.orders o JOIN sales.customers c ON 1=1";
        ComposableEngineService.RewriteCatalogs(sql, new List<EngineCatalog> { Dbx }, new[] { "sales" }, "databricks")
            .Should().Be("SELECT * FROM dbx_acme_iceberg.sales.orders o JOIN dbx_acme_iceberg.sales.customers c ON 1=1");
    }
}
