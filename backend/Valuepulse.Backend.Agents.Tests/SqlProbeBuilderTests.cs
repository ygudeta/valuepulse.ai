using Valuepulse.Backend.Agents.Tools.Helpers;

namespace Valuepulse.Backend.Agents.Tests
{
    public class SqlProbeBuilderTests
    {
        public static TheoryData<string, string, string, string, string, string> DialectCases = new()
        {
            // dialect, leftTable, rightTable, leftCol, rightCol, expectedSql
            { "postgres", "\"public\".\"orders\"", "\"public\".\"customers\"", "\"order_id\"", "\"id\"", "SELECT 1 FROM \"public\".\"orders\" a JOIN \"public\".\"customers\" b ON a.\"order_id\" = b.\"id\" LIMIT 1" },
            { "mysql", "`db`.`orders`", "`db`.`customers`", "`order_id`", "`id`", "SELECT 1 FROM `db`.`orders` a JOIN `db`.`customers` b ON a.`order_id` = b.`id` LIMIT 1" },
            { "bigquery", "`my-project.dataset.orders`", "`my-project.dataset.customers`", "`order_id`", "`id`", "SELECT 1 FROM `my-project.dataset.orders` a JOIN `my-project.dataset.customers` b ON a.`order_id` = b.`id` LIMIT 1" },
            { "databricks", "`catalog`.`schema`.`orders`", "`catalog`.`schema`.`customers`", "`order_id`", "`id`", "SELECT 1 FROM `catalog`.`schema`.`orders` a JOIN `catalog`.`schema`.`customers` b ON a.`order_id` = b.`id` LIMIT 1" },
            { "snowflake", "INDUSTRY_DATASETS.HHS.ORDERS", "INDUSTRY_DATASETS.HHS.CUSTOMERS", "ORDER_ID", "ID", "SELECT 1 FROM INDUSTRY_DATASETS.HHS.ORDERS a JOIN INDUSTRY_DATASETS.HHS.CUSTOMERS b ON a.ORDER_ID = b.ID LIMIT 1" },
            { "tsql", "[dbo].[Orders]", "[dbo].[Customers]", "[OrderID]", "[ID]", "SELECT TOP 1 1 FROM [dbo].[Orders] a JOIN [dbo].[Customers] b ON a.[OrderID] = b.[ID]" },
            { "mssql", "[dbo].[Orders]", "[dbo].[Customers]", "[OrderID]", "[ID]", "SELECT TOP 1 1 FROM [dbo].[Orders] a JOIN [dbo].[Customers] b ON a.[OrderID] = b.[ID]" },
            { "oracle", "\"HR\".\"ORDERS\"", "\"HR\".\"CUSTOMERS\"", "\"ORDER_ID\"", "\"ID\"", "SELECT 1 FROM \"HR\".\"ORDERS\" a JOIN \"HR\".\"CUSTOMERS\" b ON a.\"ORDER_ID\" = b.\"ID\" FETCH FIRST 1 ROWS ONLY" },
        };

        [Theory]
        [MemberData(nameof(DialectCases))]
        public void BuildRelationshipValidationProbe_emits_dialect_correct_sql(string dialect, string leftTable, string rightTable, string leftCol, string rightCol, string expectedSql)
        {
            var actual = SqlProbeBuilder.BuildRelationshipValidationProbe(leftTable, rightTable, leftCol, rightCol, dialect);
            actual.Should().Be(expectedSql);
        }

        [Fact]
        public void BuildRelationshipValidationProbe_uses_custom_aliases()
        {
            var sql = SqlProbeBuilder.BuildRelationshipValidationProbe(
                "\"public\".\"orders\"",
                "\"public\".\"customers\"",
                "\"order_id\"",
                "\"id\"",
                "postgres",
                leftAlias: "o",
                rightAlias: "c");

            sql.Should().Be("SELECT 1 FROM \"public\".\"orders\" o JOIN \"public\".\"customers\" c ON o.\"order_id\" = c.\"id\" LIMIT 1");
        }

        [Fact]
        public void BuildRelationshipValidationProbe_unknown_dialect_defaults_to_limit()
        {
            var sql = SqlProbeBuilder.BuildRelationshipValidationProbe(
                "orders",
                "customers",
                "order_id",
                "id",
                "some-unknown-dialect");

            sql.Should().Be("SELECT 1 FROM orders a JOIN customers b ON a.order_id = b.id LIMIT 1");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void BuildRelationshipValidationProbe_throws_when_table_or_column_missing(string? empty)
        {
            Action act = () => SqlProbeBuilder.BuildRelationshipValidationProbe(empty!, "customers", "order_id", "id", "postgres");
            act.Should().Throw<ArgumentException>();

            act = () => SqlProbeBuilder.BuildRelationshipValidationProbe("orders", empty!, "order_id", "id", "postgres");
            act.Should().Throw<ArgumentException>();

            act = () => SqlProbeBuilder.BuildRelationshipValidationProbe("orders", "customers", empty!, "id", "postgres");
            act.Should().Throw<ArgumentException>();

            act = () => SqlProbeBuilder.BuildRelationshipValidationProbe("orders", "customers", "order_id", empty!, "postgres");
            act.Should().Throw<ArgumentException>();
        }
    }
}
