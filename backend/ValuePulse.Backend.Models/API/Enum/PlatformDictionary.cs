using System.Collections.Generic;

namespace ValuePulse.Backend.Models.API.Enum
{
    public static class PlatformProvider
    {
        public static List<Platform> GetPlatforms()
        {
            return new List<Platform>
            {
                new Platform
                {
                    Key = "databricks",
                    Label = "Databricks",
                    Type = "database",
                    Image = "/proto/images/platforms/databricks.png",
                    Auth = new List<string> { "userpass" },
                    Resource = new List<ResourceParameter>
                    {
                        new ResourceParameter { Key = "host", Label = "Host", Required = true },
                        new ResourceParameter { Key = "cluster", Label = "Cluster ID", Required = true },
                        new ResourceParameter { Key = "catalog", Label = "Catalog", Required = true },
                    }
                },
                new Platform
                {
                    Key = "snowflake",
                    Label = "Snowflake",
                    Type = "database",
                    Image = "/proto/images/platforms/snowflake.png",
                    Auth = new List<string> { "userpass" },
                    Resource = new List<ResourceParameter>
                    {
                        new ResourceParameter { Key = "account", Label = "Account", Required = true },
                        new ResourceParameter { Key = "warehouse", Label = "Warehouse", Required = true },
                        new ResourceParameter { Key = "database", Label = "Database", Required = true },
                        new ResourceParameter { Key = "schema", Label = "Schema", Required = false },
                        new ResourceParameter { Key = "role", Label = "Role", Required = false },
                    }
                },
                new Platform
                {
                    Key = "mysql",
                    Label = "MySQL",
                    Type = "database",
                    Image = "/proto/images/platforms/mysql_db.png",
                    Auth = new List<string> { "userpass" },
                    Resource = new List<ResourceParameter>
                    {
                        new ResourceParameter { Key = "host", Label = "Host", Required = true },
                        new ResourceParameter { Key = "port", Label = "Port", Required = true, Fallback = 3306 },
                        new ResourceParameter { Key = "database", Label = "Database", Required = true },
                    }
                },
                new Platform
                {
                    Key = "postgresql",
                    Label = "PostgreSQL",
                    Type = "database",
                    Image = "/proto/images/platforms/pgsql_db.png",
                    Auth = new List<string> { "userpass" },
                    Resource = new List<ResourceParameter>
                    {
                        new ResourceParameter { Key = "host", Label = "Host", Required = true },
                        new ResourceParameter { Key = "port", Label = "Port", Required = true, Fallback = 5432 },
                        new ResourceParameter { Key = "database", Label = "Database", Required = true },
                    }
                },
                new Platform
                {
                    Key = "mssql",
                    Label = "MS SQL",
                    Type = "database",
                    Image = "/proto/images/platforms/mssql_db.png",
                    Auth = new List<string> { "userpass" },
                    Resource = new List<ResourceParameter>
                    {
                        new ResourceParameter { Key = "host", Label = "Host", Required = true },
                        new ResourceParameter { Key = "port", Label = "Port", Required = true, Fallback = 1433 },
                        new ResourceParameter { Key = "database", Label = "Database", Required = true },
                    }
                },
                new Platform
                {
                    Key = "oracledb",
                    Label = "OracleDB",
                    Type = "database",
                    Image = "/proto/images/platforms/oracle_db.png",
                    Auth = new List<string> { "userpass" },
                    Resource = new List<ResourceParameter>
                    {
                        new ResourceParameter { Key = "host", Label = "Host", Required = true },
                        new ResourceParameter { Key = "port", Label = "Port", Required = true, Fallback = 1521 },
                        new ResourceParameter { Key = "database", Label = "Database", Required = true },
                        new ResourceParameter { Key = "service", Label = "Service", Required = true },
                    }
                },
                new Platform
                {
                    Key = "bigquery",
                    Label = "Google BigQuery",
                    Type = "database",
                    Image = "/images/platforms/google_bigquery.png",
                    Auth = new List<string> { "serviceaccount" },
                    Resource = new List<ResourceParameter>
                    {
                        new ResourceParameter { Key = "project", Label = "Project ID", Required = true },
                        new ResourceParameter { Key = "dataset", Label = "Dataset", Required = false },
                        new ResourceParameter { Key = "region", Label = "Region", Required = false, Fallback = "US" },
                        new ResourceParameter { Key = "client_id", Label = "Client ID", Required = false },
                    }
                }
            };
        }
    }
}
