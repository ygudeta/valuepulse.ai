using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Model.Common;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.Repository.Graph
{  
    public static class MetadataMapper
    {
        // Vertex Mappers
        public static TableStatsVertex MapToTableStatsVertex(TableStats stats)
        {
            return new TableStatsVertex
            {
                Key = $"{stats.SchemaName ?? "default"}.{stats.TableName}",
                TableName = stats.TableName,
                SchemaName = stats.SchemaName,
                TableSizeInBytes = stats.TableSizeInBytes,
                EstimatedRowCount = stats.EstimatedRowCount,
                LiveRowCount = stats.LiveRowCount,
                DeadRowCount = stats.DeadRowCount,
                LastActivityTimestamp = stats.LastActivityTimestamp,
                LastActivityDescription = stats.LastActivityDescription
            };
        }

        public static TableVertex MapToTableVertex(string tableName, string schemaKey)
        {
            return new TableVertex
            {
                Key = tableName,
                Name = tableName
            };
        }

        public static SchemaVertex MapToSchemaVertex(string schemaName, string databaseKey)
        {
            return new SchemaVertex
            {
                Key = schemaName,
                Name = schemaName
            };
        }

        public static DatabaseVertex MapToDatabaseVertex(string name, string type, string host)
        {
            return new DatabaseVertex
            {
                Key = name,
                Name = name,
                Type = type,
                Host = host,
                CreatedDate = DateTime.UtcNow
            };
        }

        public static ColumnVertex MapToColumnVertex(string name, string dataType, string tableKey)
        {
            return new ColumnVertex
            {
                Key = name,
                Name = name,
                DataType = dataType 
            };
        }

        // Edge Mappers
        public static StatsForTableEdge CreateStatsForTableEdge(TableStatsVertex stats, TableVertex table)
        {
            return new StatsForTableEdge
            {
                From = $"TableStats/{stats.Key}",
                To = $"Tables/{table.Key}"
            };
        }

        //public static BelongsToEdge CreateBelongsToEdge(TableVertex table, SchemaVertex schema)
        //{
        //    return new BelongsToEdge
        //    {
        //        From = $"Tables/{table.Key}",
        //        To = $"Schemas/{schema.Key}"
        //    };
        //}

        //public static BelongsToEdge CreateBelongsToEdge(ColumnVertex column, TableVertex table)
        //{
        //    return new BelongsToEdge
        //    {
        //        From = $"Columns/{column.Key}",
        //        To = $"Tables/{table.Key}"
        //    };
        //}

        //public static InDatabaseEdge CreateInDatabaseEdge(SchemaVertex schema)
        //{
        //    return new InDatabaseEdge
        //    {
        //        From = $"Schemas/{schema.Key}",
        //        To = $"Databases/{schema.DatabaseKey}"
        //    };
        //}

        public static ForeignKeyEdge CreateForeignKeyEdge(TableVertex fromTable, TableVertex toTable)
        {
            return new ForeignKeyEdge
            {
                From = $"Tables/{fromTable.Key}",
                To = $"Tables/{toTable.Key}"
            };
        }
    } 
}
