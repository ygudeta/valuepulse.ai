using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.API.Utility;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;

[ApiController]
[Route("[controller]")]
public class QueryController : ControllerBase
{
    private readonly ILogger<MetadataJobRunnerService> _logger;
    private readonly AppDbContext _context;
    private readonly MySQLRepository _mysqlRepository;
    private readonly PostgresRepository _postgresRepository;
    private readonly OracleRepository _oraclRepository;
    private readonly DatabricksRepository _databricksRepository;
    private readonly SQLServerRepository _sqlServerRepository;
    private readonly SnowflakeRepository _snowflakeRepository;
    private readonly BigQueryRepository _bigQueryRepository;
    private readonly ArangoGraphService _graphHelper;

    public QueryController(
                            ILogger<MetadataJobRunnerService> logger,
                            AppDbContext context,
                            ArangoGraphService graphHelper,
                            MySQLRepository mysqlRepository,
                            PostgresRepository postgresRepository,
                            OracleRepository oraclRepository,
                            DatabricksRepository databricksRepository,
                            SQLServerRepository sqlServerRepository,
                            SnowflakeRepository snowflakeRepository,
                            BigQueryRepository bigQueryRepository)
    {
        _logger = logger;
        _context = context;
        _graphHelper = graphHelper;
        _mysqlRepository = mysqlRepository;
        _postgresRepository = postgresRepository;
        _oraclRepository = oraclRepository;
        _databricksRepository = databricksRepository;
        _sqlServerRepository = sqlServerRepository;
        _snowflakeRepository = snowflakeRepository;
        _bigQueryRepository = bigQueryRepository;
    }

    [HttpPost("/repository/{id}/queryold")]
    public async Task<IActionResult> ExecuteQuery(string id, [FromBody] QueryRequestModel request)
    {

        var repoId = "Table/" + id;
        var tableLineage = await _graphHelper.GetTableLineagesByTableIdAsync(repoId);
        var table = await _graphHelper.GetTableByIdAsync(repoId);
        var baseTableColumnDto = await _graphHelper.GetTableWithColumnsByFullNameAsync(table.FullName);

        var dataBaseVertex = await _graphHelper.GetDatabaseByTableIdAsync(repoId);

        var connectionDb = await _context.Connections.FindAsync(long.Parse(dataBaseVertex.ConnectionId));
        try
        {


            var result = new QueryModel();

            switch (connectionDb.PlatformName?.ToLower())
            {
                case "databricks":
                    result = await _databricksRepository.ExecuteQuery(connectionDb, request, new CancellationToken());
                    break;
                case "postgres":
                case "postgresql":
                    await _postgresRepository.ExecutePostgresQueryAsync(connectionDb, request, new CancellationToken());
                    break;
                case "mysql":
                    await _mysqlRepository.ExecuteMySqlQueryAsync(connectionDb, request, new CancellationToken());
                    break;
                case "oracle":
                    await _oraclRepository.ExecuteOracleQueryAsync(connectionDb, request, new CancellationToken());
                    break;
                case "mssql":
                    await _sqlServerRepository.ExecuteSqlServerQueryAsync(connectionDb, request, new CancellationToken());
                    break;
                case "snowflake":
                    result = await _snowflakeRepository.ExecuteQuery(connectionDb, request, new CancellationToken());
                    break;
                case "bigquery":
                    result = await _bigQueryRepository.ExecuteQuery(connectionDb, request, new CancellationToken());
                    break;
                default:
                    return BadRequest($"Unsupported platform: {connectionDb.PlatformName}");
            }

            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to execute query.");
            return StatusCode(500, "Internal server error occurred.");
        }
    }

    [HttpGet("/repository/{id}/outlineold")]
    public async Task<IActionResult> OutLine(string id)
    {
        var result = await _graphHelper.GetTablesWithColumnsByAnyIdAsync(id);

        return Ok(result);


    }
}
