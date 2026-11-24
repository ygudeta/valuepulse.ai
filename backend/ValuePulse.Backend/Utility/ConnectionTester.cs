using Microsoft.EntityFrameworkCore;
using System;
using System.Threading;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Repository;

namespace ValuePulse.Backend.API.Utility
{
    public class ConnectionTester
    {
        private PostgresRepository _postgresRepository;
        private MySQLRepository _mysqlRepository;
        private OracleRepository _oraclRepository;
        private DatabricksRepository _databricksRepository;
        private SQLServerRepository _sqlServerRepository;
        private SnowflakeRepository _snowflakeRepository;
        private BigQueryRepository _bigQueryRepository;
        private AppDbContext _context;

        public ConnectionTester(AppDbContext context, MySQLRepository mysqlRepository,
                                        PostgresRepository postgresRepository, OracleRepository oraclRepository,
                                        DatabricksRepository databricksRepository, SQLServerRepository sqlServerRepository,
                                        SnowflakeRepository snowflakeRepository, BigQueryRepository bigQueryRepository)
        {
            _context = context;
            _mysqlRepository = mysqlRepository;
            _postgresRepository = postgresRepository;
            _oraclRepository = oraclRepository;
            _databricksRepository = databricksRepository;
            _sqlServerRepository = sqlServerRepository;
            _snowflakeRepository = snowflakeRepository;
            _bigQueryRepository = bigQueryRepository;
        }

        public async Task<ConnectionTestResult> TestConnection(ConnectionPost request, CancellationToken cancellationToken)
        {
            try
            {
                bool ok;
                if (request.Platform == "postgresql")
                {
                    ok = await _postgresRepository.TestConnection(request, cancellationToken);
                }
                else if (request.Platform == "mysql")
                {
                    ok = await _mysqlRepository.TestConnection(request, cancellationToken);
                }
                else if (request.Platform == "oracledb")
                {
                    ok = await _oraclRepository.TestConnection(request, cancellationToken);
                }
                else if (request.Platform == "mssql")
                {
                    ok = await _sqlServerRepository.TestConnection(request, cancellationToken);
                }
                else if (request.Platform == "databricks")
                {
                    ok = await _databricksRepository.TestConnection(request, cancellationToken);
                }
                else if (request.Platform == "snowflake")
                {
                    ok = await _snowflakeRepository.TestConnection(request, cancellationToken);
                }
                else if (request.Platform == "bigquery")
                {
                    ok = await _bigQueryRepository.TestConnection(request, cancellationToken);
                }
                else if (ValuePulse.Backend.API.Services.WorkIq.WorkIqStorageKeys.IsStoragePlatform(request.Platform))
                {
                    // storage (WorkIQ): write, read back and delete a probe object
                    var store = ValuePulse.Backend.API.Services.WorkIq.WorkIqStorageKeys.FromConnection(
                        request.Platform, request.Resource, request.Auth?.Method, request.Auth?.Credentials);
                    try { await store.TestAsync(cancellationToken); ok = true; }
                    finally { (store as IDisposable)?.Dispose(); }
                }
                else
                {
                    return ConnectionTestResult.Fail($"Unsupported platform: {request.Platform}");
                }

                return ok ? ConnectionTestResult.Ok() : ConnectionTestResult.Fail("Connection test failed without throwing an exception.");
            }
            catch (Exception ex)
            {
                return ConnectionTestResult.Fail(ex.Message);
            }
        }

        public async Task<bool> UpdateConnectionStatus(ConnectionPost request, CancellationToken cancellationToken)
        {
            var connection = await _context.Connections.FindAsync(request.Id);
            bool status = false;

            try
            {
                if (request.Platform == "postgresql")
                {
                    status = await _postgresRepository.TestConnection(request, cancellationToken);
                }
                else if (request.Platform == "mysql")
                {
                    status = await _mysqlRepository.TestConnection(request, cancellationToken);
                }
                else if (request.Platform == "oracledb")
                {
                    status = await _oraclRepository.TestConnection(request, cancellationToken);
                }
                else if (request.Platform == "mssql")
                {
                    status = await _sqlServerRepository.TestConnection(request, cancellationToken);
                }
                else if (request.Platform == "databricks")
                {
                    status = await _databricksRepository.TestConnection(request, cancellationToken);
                }
                else if (request.Platform == "snowflake")
                {
                    status = await _snowflakeRepository.TestConnection(request, cancellationToken);
                }
                else if (request.Platform == "bigquery")
                {
                    status = await _bigQueryRepository.TestConnection(request, cancellationToken);
                }
            }
            catch (Exception)
            {
                status = false;
            }

            if (status)
                connection.Status = "Active";
            else
                connection.Status = "Suspended";

            _context.Update(connection);
            await _context.SaveChangesAsync();
            return false;
        }
    }

    public sealed class ConnectionTestResult
    {
        public bool Success { get; init; }
        public string? Error { get; init; }

        public static ConnectionTestResult Ok() => new() { Success = true };
        public static ConnectionTestResult Fail(string? error = null) => new() { Success = false, Error = error };
    }
}
