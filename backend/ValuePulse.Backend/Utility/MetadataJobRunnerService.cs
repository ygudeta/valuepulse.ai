using ValuePulse.Backend.API.ControllerModels;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Repository;

namespace ValuePulse.Backend.API.Utility
{
    public class MetadataJobRunnerService
    {
        private readonly ILogger<MetadataJobRunnerService> _logger;
        private PostgresRepository _postgresRepository;
        private MySQLRepository _mysqlRepository;
        private OracleRepository _oraclRepository;
        private DatabricksRepository _databricksRepository;
        private SQLServerRepository _sqlServerRepository;
        private SnowflakeRepository _snowflakeRepository;
        private BigQueryRepository _bigQueryRepository;
        private ClickHouseRepository? _clickHouseRepository;

        public MetadataJobRunnerService(ILogger<MetadataJobRunnerService> logger, MySQLRepository mysqlRepository,
                                        PostgresRepository postgresRepository, OracleRepository oraclRepository,
                                        DatabricksRepository databricksRepository, SQLServerRepository sqlServerRepository,
                                        SnowflakeRepository snowflakeRepository, BigQueryRepository bigQueryRepository,
                                        ClickHouseRepository? clickHouseRepository = null)
        {
            _clickHouseRepository = clickHouseRepository;
            _logger = logger;
            _mysqlRepository = mysqlRepository;
            _postgresRepository = postgresRepository;
            _oraclRepository = oraclRepository;
            _databricksRepository = databricksRepository;
            _sqlServerRepository = sqlServerRepository;
            _snowflakeRepository = snowflakeRepository;
            _bigQueryRepository = bigQueryRepository;
        }

        public async Task RunJobAsync(ConnectionDB connection, string platform, CancellationToken cancellationToken)
        {
            if (connection == null || string.IsNullOrWhiteSpace(platform))
            {
                _logger.LogWarning("❌ Invalid request: missing connection or platform.");
                return;
            }

            var platformKey = platform.Trim().ToLowerInvariant();
            _logger.LogInformation("🏁 Starting metadata job for {Name} on {Platform}", connection.Name, platformKey);

            try
            {
                switch (platformKey)
                {
                    case "postgresql":
                        await _postgresRepository.SaveMetadataAsync(connection.Id, connection, cancellationToken);
                        break;

                    case "mysql":
                    case "mariadb":
                        await _mysqlRepository.SaveMetadataAsync(connection.Id, connection, cancellationToken);
                        break;

                    case "clickhouse":
                        if (_clickHouseRepository == null) { _logger.LogWarning("ClickHouse repository isn't available."); return; }
                        await _clickHouseRepository.SaveMetadataAsync(connection.Id, connection, cancellationToken);
                        break;

                    case "oracledb":
                        await _oraclRepository.SaveMetadataAsync(connection.Id, connection, cancellationToken);
                        break;

                    case "mssql":
                        await _sqlServerRepository.SaveMetadataAsync(connection.Id, connection, cancellationToken);
                        break;

                    case "databricks":
                        await _databricksRepository.SaveMetadataAsync(connection.Id, connection, cancellationToken);
                        break;

                    case "snowflake":
                        await _snowflakeRepository.SaveMetadataAsync(connection.Id, connection, cancellationToken);
                        break;

                    case "bigquery":
                        await _bigQueryRepository.SaveMetadataAsync(connection.Id, connection, cancellationToken);
                        break;

                    default:
                        _logger.LogWarning("⚠️ Unsupported platform: {Platform}", platformKey);
                        return;
                }

                _logger.LogInformation("✅ Finished metadata job for {Name} on {Platform}", connection.Name, platformKey);
            }
            catch (OperationCanceledException ex)
            {
                _logger.LogWarning("🛑 Metadata job for {Name} on {Platform} was cancelled", connection.Name, platformKey);
                throw; // Propagate so the job is marked Failed instead of silently Succeeded.
            }
            
            catch (Exception ex)
            {
                _logger.LogError(ex, "🔥 Metadata job for {Name} on {Platform} failed with error", connection.Name, platformKey);
                throw; // Re-throw so Hangfire marks the job as failed
            }
        }

    }
}
