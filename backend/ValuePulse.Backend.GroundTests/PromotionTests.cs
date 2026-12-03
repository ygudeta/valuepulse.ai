using ValuePulse.Backend.API.Services.Promotion;
using Xunit;

namespace GroundTests;

public class PromotionTests
{
    private static string R(string sql) => PromotionService.RenameDatabases(sql, new Dictionary<string, string> { ["VALUEPULSE_DEV"] = "VALUEPULSE_PROD", ["dev_catalog"] = "prod_catalog" });

    [Theory]
    [InlineData("SELECT * FROM VALUEPULSE_DEV.GOLD.SALES", "SELECT * FROM VALUEPULSE_PROD.GOLD.SALES")]                         // Snowflake
    [InlineData("SELECT * FROM \"VALUEPULSE_DEV\".\"GOLD\".\"SALES\"", "SELECT * FROM \"VALUEPULSE_PROD\".\"GOLD\".\"SALES\"")]   // quoted
    [InlineData("FROM valuepulse_dev.gold.sales s JOIN VALUEPULSE_DEV.GOLD.X x", "FROM VALUEPULSE_PROD.gold.sales s JOIN VALUEPULSE_PROD.GOLD.X x")] // case
    [InlineData("SELECT * FROM `dev_catalog`.`airlines`.`flights`", "SELECT * FROM `prod_catalog`.`airlines`.`flights`")]         // Databricks / BigQuery
    [InlineData("SELECT * FROM [dev_catalog].[dbo].[t]", "SELECT * FROM [prod_catalog].[dbo].[t]")]                               // SQL Server
    [InlineData("SELECT 'VALUEPULSE_DEV' AS env, MY_VALUEPULSE_DEV.X.Y", "SELECT 'VALUEPULSE_DEV' AS env, MY_VALUEPULSE_DEV.X.Y")] // not a qualifier / part of a word
    [InlineData("SELECT a.VALUEPULSE_DEV FROM t a", "SELECT a.VALUEPULSE_DEV FROM t a")]                                          // a column, not followed by a dot
    public void Renames_only_database_qualifiers(string input, string expected) => Assert.Equal(expected, R(input));
}
