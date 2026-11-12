using ArangoDBNetStandard.CursorApi.Models;
using ArangoDBNetStandard;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.Repository.Graph;
using MySqlX.XDevAPI;
using ValuePulse.Backend.Models.Graph;
using Apache.Arrow;
using ValuePulse.Backend.Models.Graph.DTO;

namespace ValuePulse.Backend.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class DatabaseMetadataController : ControllerBase
    {
        private readonly ArangoGraphService _graphHelper;
        private readonly MetadataTraversalService traversalService;

        public DatabaseMetadataController(ArangoGraphService graphHelper)
        {
            _graphHelper = graphHelper;

            traversalService = new MetadataTraversalService(graphHelper._client);
        }
        [HttpGet("GetMetaData/{DBName}")]
        public async Task<ActionResult<IEnumerable<DatabaseHierarchy>>> GetMetaData(string DBName)
        {
            var result = await traversalService.GetFullMetadataHierarchy(DBName);

            return Ok(result);
        }

        [HttpGet("databases")]
        public async Task<ActionResult<IEnumerable<DatabaseVertex>>> GetAllDatabases()
        {
            return Ok(await traversalService.GetAllDatabases());
        }

        [HttpGet("databases/{name}")]
        public async Task<ActionResult<DatabaseVertex>> GetDatabaseByName(string name)
        {
            var db = await traversalService.GetDatabaseByNameAsync(name);

            if (db == null) return NotFound();
            return Ok(db);
        }

        [HttpGet("schemas/{databaseId}")]
        public async Task<ActionResult<IEnumerable<SchemaVertex>>> GetSchemasForDatabase(string databaseId)
        {
            var Id = "Database/" + databaseId;
            var result = await traversalService.GetSchemasForDatabase(Id);

            return Ok(result);
        }

        [HttpGet("schemas/deep/{databaseId}")]
        public async Task<ActionResult<IEnumerable<SchemaWithTablesDto>>> GetSchemasAndDeeper(string databaseId)
        {
            var Id = "Database/" + databaseId;
            var result = await traversalService.GetSchemaDeeper(Id);

            return Ok(result);
        }

        [HttpGet("tables/{schemaId}")]
        public async Task<ActionResult<IEnumerable<TableVertex>>> GetTablesForSchema(string schemaId)
        {
            var Id = "Schema/" + schemaId;
            var result = await traversalService.GetTablesForSchema(Id);

            return Ok(result);
        }

        [HttpGet("tables/deep/{schemaId}")]
        public async Task<ActionResult<IEnumerable<SchemaWithTablesDto>>> GetTableAndDeeper(string schemaId)
        {
            var Id = "Schema/" + schemaId;
            var result = await traversalService.GetTableDeeper(Id);

            return Ok(result);
        }

        [HttpGet("columns/{tableId}")]
        public async Task<ActionResult<IEnumerable<ColumnVertex>>> GetColumnsForTable(string tableId)
        {
            var Id = "Table/" + tableId;
            var result = await traversalService.GetColumnsForTable(Id);

            return Ok(result);
        }

        [HttpGet("tablestats/{tableId}")]
        public async Task<ActionResult<IEnumerable<TableStatsVertex>>> GetStatsForTable(string tableId)
        {
            var Id = "Table/" + tableId;
            var result = await traversalService.GetTableStatsForTable(Id);

            return Ok(result);
        }
    }

}
