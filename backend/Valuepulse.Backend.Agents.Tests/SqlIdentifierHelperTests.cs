using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.Graph;

namespace Valuepulse.Backend.Agents.Tests;

public class SqlIdentifierHelperTests
{
    public static TheoryData<string, string, string> FullyQualifiedTableCases => new()
    {
        // dialect, dotted input, expected (verbatim SQL fragment)
        { "databricks", "industry.airlines.booking", "`industry`.`airlines`.`booking`" },
        { "snowflake", "INDUSTRY_DATASETS.HHS.BENEFIT_APPLICATION", "INDUSTRY_DATASETS.HHS.BENEFIT_APPLICATION" },
        { "snowflake", "Db.Schema.MyTable", "\"Db\".\"Schema\".\"MyTable\"" },
        { "postgres", "public.orders", "\"public\".\"orders\"" },
        { "mysql", "db.orders", "`db`.`orders`" },
        { "oracle", "HR.EMPLOYEES", "\"HR\".\"EMPLOYEES\"" },
        // Three-part names: Oracle SQL is schema.table — drop leading catalog/service segment(s)
        { "oracle", "ORCL.ORACLE_OPERATIONAL.OPPORTUNITY", "\"ORACLE_OPERATIONAL\".\"OPPORTUNITY\"" },
        { "tsql", "dbo.Orders", "[dbo].[Orders]" },
        { "mssql", "dbo.Orders", "[dbo].[Orders]" },
        { "postgresql", "public.orders", "\"public\".\"orders\"" },
        { "spark", "cat.sch.tbl", "`cat`.`sch`.`tbl`" },
        { "bigquery", "my-project.dataset.table", "`my-project.dataset.table`" },
        { "bigquery", "dataset.table", "`dataset.table`" },
    };

    [Theory]
    [MemberData(nameof(FullyQualifiedTableCases))]
    public void QuoteFullNameFromDottedString_matches_TableNameQuoter_semantics(string dialect, string input, string expected)
    {
        SqlIdentifierHelper.QuoteFullNameFromDottedString(input, dialect).Should().Be(expected);
        TableNameQuoter.Quote(input, dialect).Should().Be(expected);
    }

    public static TheoryData<string, string, string> ColumnIdentifierCases => new()
    {
        { "databricks", "col_a", "`col_a`" },
        { "snowflake", "APPLICATION_ID", "APPLICATION_ID" },
        { "snowflake", "application_id", "\"application_id\"" },
        { "postgres", "user_id", "\"user_id\"" },
        { "mysql", "user_id", "`user_id`" },
        { "oracle", "ENAME", "\"ENAME\"" },
        { "tsql", "OrderID", "[OrderID]" },
        { "mssql", "OrderID", "[OrderID]" },
        { "bigquery", "user_id", "`user_id`" },
        { "bigquery", "user id", "`user id`" },
        { "bigquery", "user-id", "`user-id`" },
    };

    [Theory]
    [MemberData(nameof(ColumnIdentifierCases))]
    public void FormatColumnIdentifier_emits_dialect_correct_token(string dialect, string column, string expected)
    {
        SqlIdentifierHelper.FormatColumnIdentifier(column, dialect).Should().Be(expected);
        SqlIdentifierHelper.QuoteIdentifier(column, dialect).Should().Be(expected);
    }

    [Fact]
    public void BuildQuotedFullName_from_TableVertex_oracle_ignores_database_uses_schema_table()
    {
        var table = new TableVertex
        {
            DataBaseName = "ORCL",
            SchemaName = "ORACLE_OPERATIONAL",
            Name = "OPPORTUNITY"
        };

        SqlIdentifierHelper.BuildQuotedFullName(table, "oracle")
            .Should().Be("\"ORACLE_OPERATIONAL\".\"OPPORTUNITY\"");
    }

    [Fact]
    public void BuildQuotedFullName_from_TableVertex_uses_table_quoter_not_per_segment_double_quote_for_snowflake()
    {
        var table = new TableVertex
        {
            DataBaseName = "INDUSTRY_DATASETS",
            SchemaName = "HHS",
            Name = "BENEFIT_APPLICATION"
        };

        var sql = SqlIdentifierHelper.BuildQuotedFullName(table, "snowflake");
        sql.Should().Be("INDUSTRY_DATASETS.HHS.BENEFIT_APPLICATION");
    }

    [Fact]
    public void BuildQuotedNameLookup_returns_same_as_vertex_full_name_path()
    {
        var table = new TableVertex
        {
            Key = "tbl1",
            FullName = "cat.sch.t",
            DataBaseName = "cat",
            SchemaName = "sch",
            Name = "t"
        };
        var dto = new TableEmbeddingDto { TableVertex = table };
        var lookup = SqlIdentifierHelper.BuildQuotedNameLookup(new List<TableEmbeddingDto> { dto }, "databricks");
        lookup["tbl1"].Should().Be("`cat`.`sch`.`t`");
        lookup["cat.sch.t"].Should().Be("`cat`.`sch`.`t`");
    }
}
