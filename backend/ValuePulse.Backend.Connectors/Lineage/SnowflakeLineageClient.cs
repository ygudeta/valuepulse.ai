 

using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using MySqlX.XDevAPI.Common;
using Microsoft.Extensions.Logging;
using Snowflake.Data.Client;

namespace ValuePulse.Backend.Connectors.Lineage
{
    /// <summary>Lineage rows plus whether lineage could not be read at all (both directions failed).</summary>
    public class SnowflakeLineageResult
    {
        public List<LineageRelationship> Relationships { get; set; } = new List<LineageRelationship>();
        public bool Unavailable { get; set; }
    }

    /// <summary>
    /// Represents a single entry for a Snowflake object involved in lineage.
    /// </summary>
    public class SnowflakeObjectReference
    {
        public string Database { get; set; }
        public string Schema { get; set; }
        public string ObjectDomain { get; set; }
        public string ObjectName { get; set; }
        public string ObjectId { get; set; }
        public string ColumnName { get; set; }
        public string ColumnId { get; set; }
    }


    public class LineageRelationship
    {
        /// <summary>
        /// The object that was read from (upstream).
        /// </summary>
        public SnowflakeObjectReference Source { get; set; }

        /// <summary>
        /// The object that was written to (downstream).
        /// </summary>
        public SnowflakeObjectReference Target { get; set; }

        /// <summary>
        /// The ID of the query that caused this relationship.
        /// </summary>
        public string QueryId { get; set; }

        /// <summary>
        /// The timestamp when the query ran.
        /// </summary>
        public DateTime QueryTime { get; set; }

        /// <summary>
        /// The type of query (e.g., 'SELECT', 'INSERT', 'UPDATE', 'CREATE TABLE AS SELECT').
        /// </summary>
        public string QueryType { get; set; }

        public int Distance { get; set; }
        public string SourceStatus { get; set; }
        public string TargetStatus { get; set; }
    }


    /// <summary>
    /// A client class to interact with Snowflake to retrieve lineage data.
    /// This class provides multiple methods for fetching lineage for testing purposes.
    /// </summary>
    public class SnowflakeLineageClient : IDisposable
    {
        private readonly string _connectionString;
        private readonly ILogger _logger;
        private SnowflakeDbConnection _connection;

        public SnowflakeLineageClient(string connectionString, ILogger logger = null)
        {
            _connectionString = connectionString;
            _logger = logger;
        }

        private async Task OpenConnectionAsync()
        {
            if (_connection == null || _connection.State == ConnectionState.Closed)
            {
                _connection = new SnowflakeDbConnection(_connectionString);
                await _connection.OpenAsync();
                Console.WriteLine("Snowflake connection opened.");
            }
        }

        private async Task CloseConnectionAsync()
        {
            if (_connection != null && _connection.State == ConnectionState.Open)
            {
                await _connection.CloseAsync();
                Console.WriteLine("Snowflake connection closed.");
            }
        }

        protected virtual async Task<List<Dictionary<string, object>>> ExecuteQueryAsync(string sqlQuery)
        {
            await OpenConnectionAsync();

            using (var command = _connection.CreateCommand())
            {
                command.CommandText = sqlQuery;
                Console.WriteLine($"Executing query: {sqlQuery}");

                var results = new List<Dictionary<string, object>>();
                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        var row = new Dictionary<string, object>();
                        for (int i = 0; i < reader.FieldCount; i++)
                        {
                            row[reader.GetName(i)] = reader.GetValue(i);
                        }
                        results.Add(row);
                    }
                }
                return results;
            }
        }

        /// <summary>
        /// [ORIGINAL METHOD] Fetches lineage using the SNOWFLAKE.CORE.GET_LINEAGE function.
        /// NOTE: This function is in Private Preview and may not be enabled on all accounts.
        /// </summary>
        public async Task<List<LineageRelationship>> GetFullLineage_Preview(string fullyQualifiedObjectName, string objectDomain = "TABLE", int distance = 5)
        {
            return (await GetFullLineageWithStatus(fullyQualifiedObjectName, objectDomain, distance)).Relationships;
        }

        /// <summary>
        /// Escapes a value for use inside a Snowflake single-quoted string literal:
        /// doubles single quotes and backslashes so the value cannot end the literal.
        /// </summary>
        public static string EscapeLiteral(string value)
        {
            return (value ?? string.Empty).Replace("\\", "\\\\").Replace("'", "''");
        }

        /// <summary>Builds the GET_LINEAGE query with every text argument escaped.</summary>
        public static string BuildLineageSql(string fullyQualifiedObjectName, string objectDomain, string direction, int distance)
        {
            return $@"
                    SELECT *
                    FROM TABLE(SNOWFLAKE.CORE.GET_LINEAGE(
                        '{EscapeLiteral(fullyQualifiedObjectName?.ToUpper())}',
                        '{EscapeLiteral(objectDomain?.ToUpper())}',
                        '{EscapeLiteral(direction?.ToUpper())}',
                        {distance}
                    ));
                ";
        }

        /// <summary>
        /// Like GetFullLineage_Preview, but also says when lineage could not be read:
        /// Unavailable is true when both directions failed (so "empty" is not mistaken for "no lineage").
        /// </summary>
        public async Task<SnowflakeLineageResult> GetFullLineageWithStatus(string fullyQualifiedObjectName, string objectDomain = "TABLE", int distance = 5)
        {
            string[] directions = new[] { "UPSTREAM", "DOWNSTREAM" };
            var relationships = new List<LineageRelationship>();
            int failed = 0;

            foreach (var direction in directions)
            {
                string sqlQuery = BuildLineageSql(fullyQualifiedObjectName, objectDomain, direction, distance);

                try
                {
                    var rawResults = await ExecuteQueryAsync(sqlQuery);

                    foreach (var row in rawResults)
                    {
                        

                        var sourceDb = row["SOURCE_OBJECT_DATABASE"]?.ToString();
                        var sourceSchema = row["SOURCE_OBJECT_SCHEMA"]?.ToString();
                        var sourceName = row["SOURCE_OBJECT_NAME"]?.ToString();

                        var targetDb = row["TARGET_OBJECT_DATABASE"]?.ToString();
                        var targetSchema = row["TARGET_OBJECT_SCHEMA"]?.ToString();
                        var targetName = row["TARGET_OBJECT_NAME"]?.ToString();

                        var source = new SnowflakeObjectReference
                        {
                            Database = sourceDb,
                            Schema = sourceSchema,
                            ObjectName = $"{sourceDb}.{sourceSchema}.{sourceName}",  
                            ObjectDomain = row["SOURCE_OBJECT_DOMAIN"]?.ToString()
                        };

                        var target = new SnowflakeObjectReference
                        {
                            Database = targetDb,
                            Schema = targetSchema,
                            ObjectName = $"{targetDb}.{targetSchema}.{targetName}",  
                            ObjectDomain = row["TARGET_OBJECT_DOMAIN"]?.ToString()
                        };
                        relationships.Add(new LineageRelationship
                        {
                            Source = source,
                            Target = target,
                            Distance = row.ContainsKey("DISTANCE") && int.TryParse(row["DISTANCE"]?.ToString(), out var d) ? d : 0,
                            SourceStatus = row.ContainsKey("SOURCE_STATUS") ? row["SOURCE_STATUS"]?.ToString() : null,
                            TargetStatus = row.ContainsKey("TARGET_STATUS") ? row["TARGET_STATUS"]?.ToString() : null
                        });
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    _logger?.LogWarning(ex, "Snowflake lineage failed for {ObjectName}, direction {Direction}: {Error}",
                        fullyQualifiedObjectName, direction, ex.Message);
                    // Continue to the next direction even if one fails.
                }
            }

            return new SnowflakeLineageResult
            {
                Relationships = relationships,
                Unavailable = failed == directions.Length
            };
        }

        /// <summary>
        /// [REVISED METHOD] Fetches lineage using the SNOWFLAKE.ACCOUNT_USAGE.ACCESS_HISTORY view.
        /// NOTE: This is the generally available and recommended approach for runtime lineage.
        /// Data may have a latency of up to 3 hours to appear in the view.
        /// </summary>
        //public async Task<List<LineageRelationship>> GetFullLineage_AccessHistory(string fullyQualifiedObjectName, string objectDomain = "TABLE", int lookbackDays = 30)
        //{
        //    Console.WriteLine($"Fetching lineage for object: {fullyQualifiedObjectName} using SNOWFLAKE.ACCOUNT_USAGE.ACCESS_HISTORY.");

        //    string sqlQuery = $@"
        //        WITH all_lineage AS (
        //            SELECT
        //                q.QUERY_ID,
        //                q.QUERY_TYPE,
        //                q.START_TIME,
        //                read.value:objectName::string as source_object_name,
        //                read.value:objectDomain::string as source_object_domain,
        //                modified.value:objectName::string as target_object_name,
        //                modified.value:objectDomain::string as target_object_domain
        //            FROM SNOWFLAKE.ACCOUNT_USAGE.QUERY_HISTORY q,
        //                 LATERAL FLATTEN(input => q.OBJECTS_READ) read,
        //                 LATERAL FLATTEN(input => q.OBJECTS_MODIFIED) modified
        //            WHERE q.START_TIME >= DATEADD('day', -{lookbackDays}, CURRENT_TIMESTAMP())
        //              AND ARRAY_SIZE(q.OBJECTS_READ) > 0
        //              AND ARRAY_SIZE(q.OBJECTS_MODIFIED) > 0
        //              AND (
        //                   EXISTS (
        //                        SELECT 1 FROM TABLE(FLATTEN(input => q.OBJECTS_MODIFIED)) f
        //                        WHERE f.value:objectName::string = '{fullyQualifiedObjectName.ToUpper()}'
        //                   )
        //                   OR
        //                   EXISTS (
        //                        SELECT 1 FROM TABLE(FLATTEN(input => q.OBJECTS_READ)) f
        //                        WHERE f.value:objectName::string = '{fullyQualifiedObjectName.ToUpper()}'
        //                   )
        //              )
        //        )
        //        SELECT *
        //        FROM all_lineage
        //        WHERE source_object_name IS NOT NULL
        //          AND target_object_name IS NOT NULL
        //          AND source_object_name != target_object_name;
        //    ";

        //    var relationships = new List<LineageRelationship>();
        //    try
        //    {
        //        var rawResults = await ExecuteQueryAsync(sqlQuery);

        //        foreach (var row in rawResults)
        //        {
        //            // For ACCESS_HISTORY, we only get the object name directly
        //            // Parsing the FQN to populate database/schema
        //            var sourceNameParts = row["SOURCE_OBJECT_NAME"]?.ToString().Split('.');
        //            var targetNameParts = row["TARGET_OBJECT_NAME"]?.ToString().Split('.');

        //            var sourceObj = new SnowflakeObjectReference
        //            {
        //                Database = sourceNameParts?.Length > 1 ? sourceNameParts[0] : null,
        //                Schema = sourceNameParts?.Length > 1 ? sourceNameParts[1] : null,
        //                ObjectName = sourceNameParts?.LastOrDefault(),
        //                ObjectDomain = row["SOURCE_OBJECT_DOMAIN"]?.ToString()
        //            };

        //            var targetObj = new SnowflakeObjectReference
        //            {
        //                Database = targetNameParts?.Length > 1 ? targetNameParts[0] : null,
        //                Schema = targetNameParts?.Length > 1 ? targetNameParts[1] : null,
        //                ObjectName = targetNameParts?.LastOrDefault(),
        //                ObjectDomain = row["TARGET_OBJECT_DOMAIN"]?.ToString()
        //            };

        //            relationships.Add(new LineageRelationship
        //            {
        //                Source = sourceObj,
        //                Target = targetObj,
        //                QueryId = row["QUERY_ID"]?.ToString(),
        //                QueryTime = row.ContainsKey("START_TIME") && row["START_TIME"] is DateTime ? (DateTime)row["START_TIME"] : DateTime.MinValue,
        //                QueryType = row["QUERY_TYPE"]?.ToString(),
        //                Distance = 1 // Each relationship found represents a direct, single-hop link.
        //            });
        //        }
        //    }
        //    catch (Exception ex)
        //    {
        //        Console.WriteLine($"ERROR querying SNOWFLAKE.ACCOUNT_USAGE.ACCESS_HISTORY: {ex.Message}");
        //        // Return an empty list on failure.
        //    }

        //    Console.WriteLine($"Found {relationships.Count} lineage relationships for {fullyQualifiedObjectName} using the ACCESS_HISTORY method.");
        //    return relationships;
        //}

        public void Dispose()
        {
            _connection?.Dispose();
            _connection = null;
            Console.WriteLine("Snowflake connection disposed.");
        }
    }
}
 