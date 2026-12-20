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
                    Key = "mariadb",
                    Label = "MariaDB",
                    Type = "database",
                    Image = "/proto/images/platforms/mariadb_db.svg",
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
                    Key = "clickhouse",
                    Label = "ClickHouse",
                    Type = "database",
                    Image = "/proto/images/platforms/clickhouse_db.svg",
                    Auth = new List<string> { "userpass" },
                    Resource = new List<ResourceParameter>
                    {
                        new ResourceParameter { Key = "host", Label = "Host", Required = true },
                        new ResourceParameter { Key = "port", Label = "Port (HTTP)", Required = true, Fallback = 8123 },
                        new ResourceParameter { Key = "database", Label = "Database", Required = true, Fallback = "default" },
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
                ,
                // Storage (WorkIQ files): not databases, so no metadata extraction runs on them
                new Platform
                {
                    Key = "s3",
                    Label = "Amazon S3",
                    Type = "storage",
                    Image = "/images/platforms/amazon_s3.png",
                    Auth = new List<string> { "accesskey", "iamrole" },
                    Resource = new List<ResourceParameter>
                    {
                        new ResourceParameter { Key = "bucket", Label = "Bucket", Required = true },
                        new ResourceParameter { Key = "region", Label = "Region", Required = true, Fallback = "us-east-1" },
                        new ResourceParameter { Key = "prefix", Label = "Folder prefix", Required = false },
                        new ResourceParameter { Key = "endpoint", Label = "Custom endpoint (S3-compatible)", Required = false },
                    }
                },
                new Platform
                {
                    Key = "gcs",
                    Label = "Google Cloud Storage",
                    Type = "storage",
                    Image = "/images/platforms/google_cloud_storage.png",
                    // a service account key (native API) or HMAC keys (Google's S3-compatible endpoint)
                    Auth = new List<string> { "serviceaccount", "accesskey" },
                    Resource = new List<ResourceParameter>
                    {
                        new ResourceParameter { Key = "bucket", Label = "Bucket", Required = true },
                        new ResourceParameter { Key = "project", Label = "Project ID", Required = false },
                        new ResourceParameter { Key = "prefix", Label = "Folder prefix", Required = false },
                    }
                },
                new Platform
                {
                    Key = "adls",
                    Label = "Azure Data Lake Storage",
                    Type = "storage",
                    Image = "/images/platforms/azure_storage.png",
                    Auth = new List<string> { "accountkey", "sastoken", "connectionstring" },
                    Resource = new List<ResourceParameter>
                    {
                        new ResourceParameter { Key = "account", Label = "Storage account", Required = true },
                        new ResourceParameter { Key = "container", Label = "Container (file system)", Required = true },
                        new ResourceParameter { Key = "prefix", Label = "Folder prefix", Required = false },
                    }
                }
            };
        }
    }
}
