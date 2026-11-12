using ArangoDBNetStandard;
using ArangoDBNetStandard.CursorApi.Models;
using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DTO; 

public class MetadataTraversalService
{
    private readonly ArangoDBClient _client;

    public MetadataTraversalService(ArangoDBClient client)
    {
        _client = client;
    }

    public async Task<List<DatabaseHierarchy>> GetFullMetadataHierarchy(string dbName)
    {
        //var databases = await GetAllDatabases();
        var db = await GetDatabaseByNameAsync(dbName);
        var result = new List<DatabaseHierarchy>();

        var dbHierarchy = new DatabaseHierarchy { Database = db };
        var schemas = await GetSchemasForDatabase(db.Id);

        foreach (var schema in schemas)
        {
            var schemaHierarchy = new SchemaHierarchy { Schema = schema };
            var tables = await GetTablesForSchema(schema.Id);

            foreach (var table in tables)
            {
                var tableHierarchy = new TableHierarchy { Table = table };
                tableHierarchy.Columns = await GetColumnsForTable(table.Id);
                tableHierarchy.Stats = (await GetTableStatsForTable(table.Id)).FirstOrDefault();
                schemaHierarchy.Tables.Add(tableHierarchy);
            }

            dbHierarchy.Schemas.Add(schemaHierarchy);
        }

        result.Add(dbHierarchy);

        //foreach (var db in databases)
        //{
        //    var dbHierarchy = new DatabaseHierarchy { Database = db };
        //    var schemas = await GetSchemasForDatabase(db.Id);

        //    foreach (var schema in schemas)
        //    {
        //        var schemaHierarchy = new SchemaHierarchy { Schema = schema };
        //        var tables = await GetTablesForSchema(schema.Id);

        //        foreach (var table in tables)
        //        {
        //            var tableHierarchy = new TableHierarchy { Table = table };
        //            tableHierarchy.Columns = await GetColumnsForTable(table.Id);
        //            tableHierarchy.Stats = (await GetTableStatsForTable(table.Id)).FirstOrDefault();
        //            schemaHierarchy.Tables.Add(tableHierarchy);
        //        }

        //        dbHierarchy.Schemas.Add(schemaHierarchy);
        //    }

        //    result.Add(dbHierarchy);
        //}

        return result;
    }

    public async Task<IEnumerable<DatabaseVertex>> GetAllDatabases() =>
            (await _client.Cursor.PostCursorAsync<DatabaseVertex>(
                new PostCursorBody
                {
                    Query = "FOR db IN Database RETURN db"
                })).Result;

    public async Task<DatabaseVertex?> GetDatabaseByNameAsync(string databaseName)
    {
        var query = new PostCursorBody
        {
            Query = "FOR db IN Database FILTER db.Name == @name RETURN db",
            BindVars = new Dictionary<string, object>
        {
            { "name", databaseName }
        }
        };

        var result = await _client.Cursor.PostCursorAsync<DatabaseVertex>(query);
        return result.Result.FirstOrDefault();
    }

    public async Task<IEnumerable<SchemaVertex>> GetSchemasForDatabase(string dbId) =>
        (await _client.Cursor.PostCursorAsync<SchemaVertex>(
            new PostCursorBody
            {
                Query = "FOR v IN 1..1 OUTBOUND @dbId HasSchema RETURN v",
                BindVars = new Dictionary<string, object> { ["dbId"] = dbId }
            })).Result;

    public async Task<IEnumerable<SchemaWithTablesDto>> GetSchemaDeeper(string dbId)
    {
        var result = await _client.Cursor.PostCursorAsync<SchemaWithTablesDto>(
            new PostCursorBody
            {
                Query = @"
            FOR schema IN 1..1 OUTBOUND @dbId HasSchema
                LET table = (
                    FOR table IN 1..1 OUTBOUND schema._id HasTable
                        RETURN table
                )
                RETURN {
                    schema: schema,
                    tables: table
                }",
                BindVars = new Dictionary<string, object>
                {
                    ["dbId"] = dbId
                }
            });
        return result.Result;

    }

    public async Task<IEnumerable<TableVertex>> GetTablesForSchema(string schemaId) =>
        (await _client.Cursor.PostCursorAsync<TableVertex>(
            new PostCursorBody
            {
                Query = "FOR v IN 1..1 OUTBOUND @schemaId HasTable RETURN v",
                BindVars = new Dictionary<string, object> { ["schemaId"] = schemaId }
            })).Result;

    public async Task<IEnumerable<TableWithColumnsDto>> GetTableDeeper(string schemaId)
    {
        var result = await _client.Cursor.PostCursorAsync<TableWithColumnsDto>(
            new PostCursorBody
            {
                Query = @"
            FOR table IN 1..1 OUTBOUND @schemaId HasTable
                LET column = (
                    FOR col IN 1..1 OUTBOUND table._id HasColumn
                        RETURN col
                )
                RETURN {
                    table: table,
                    columns: column
                }",
                BindVars = new Dictionary<string, object>
                {
                    ["schemaId"] = schemaId
                }
            });
        return result.Result;

    }
    public async Task<IEnumerable<ColumnVertex>> GetColumnsForTable(string tableId) =>
        (await _client.Cursor.PostCursorAsync<ColumnVertex>(
            new PostCursorBody
            {
                Query = "FOR v IN 1..1 OUTBOUND @tableId HasColumn RETURN v",
                BindVars = new Dictionary<string, object> { ["tableId"] = tableId }
            })).Result;

    public async Task<IEnumerable<TableStatsVertex>> GetTableStatsForTable(string tableId) =>
        (await _client.Cursor.PostCursorAsync<TableStatsVertex>(
            new PostCursorBody
            {
                Query = "FOR v IN 1..1 OUTBOUND @tableId HasStats RETURN v",
                BindVars = new Dictionary<string, object> { ["tableId"] = tableId }
            })).Result;

}