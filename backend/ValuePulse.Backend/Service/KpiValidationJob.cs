using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.Profiling;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    public class KpiValidationJob : BackgroundService
    {
        private readonly ArangoGraphService _graphHelper;
        private readonly SqlGlotClient _sqlGlotClient;
        private readonly DialectProviderFactory _dialectFactory;

        public KpiValidationJob(ArangoGraphService graphHelper, SqlGlotClient sqlGlotClient, DialectProviderFactory dialectFactory)
        {
            _graphHelper = graphHelper;
            _sqlGlotClient = sqlGlotClient;
            _dialectFactory = dialectFactory;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            Console.WriteLine("KpiValidationJob started.");

            while (!stoppingToken.IsCancellationRequested)
            {
                Console.WriteLine($"KpiValidationJob iteration started at {DateTime.UtcNow:O}");

                var untestedKpis = await _graphHelper.GetAllUntestedKpisAsync();

                Console.WriteLine($"Found {untestedKpis.Count()} untested KPIs.");

                foreach (var kpi in untestedKpis)
                {
                    Console.WriteLine($"Processing KPI: {kpi.Key}, Title: {kpi.Title}");

                    try
                    {
                        var tableWithColumns = await _graphHelper.GetTableWithColumnsByIdAsync("Table/" + kpi.TableId);

                        // Convert the stored dialect to a canonical SqlGlot name via the mapper.
                        // Handles both SqlGlot names ('postgres'/'tsql') and platform names
                        // ('postgresql'/'mssql'). Single source of truth: SqlDialectMapper.
                        var rawDialect = kpi.Dialect?.Trim().ToLowerInvariant();
                        var sqlDialectEnum = SqlDialectMapper.FromSqlGlotString(rawDialect)
                                        ?? SqlDialectMapper.MapPlatformToSqlDialect(rawDialect);

                        if (sqlDialectEnum == null)
                        {
                            Console.WriteLine($"Skipping KPI {kpi.Key}: unsupported dialect '{kpi.Dialect}'.");
                            continue;
                        }

                        string safeSqlGlotDialect = sqlDialectEnum.Value.ToSqlGlotString();

                        var schema = MapToSqlGlotSchema(tableWithColumns, safeSqlGlotDialect);

                        var scoreResponse = await _sqlGlotClient.ScoreQueryAsync(kpi.Sql, safeSqlGlotDialect, schema);

                        await _graphHelper.PatchVertexAsync("TableKpi", kpi.Key, new
                        {
                            IsTested = true,
                            IsValid = true,
                            Score = scoreResponse.Score,
                            ScoreReasons = scoreResponse.Reasons ?? new List<string>(),
                            LastTestedAt = DateTime.UtcNow,
                            NormalizedSql = scoreResponse.NormalizedSql
                        });
                    }
                    catch (Exception ex)
                    {
                        // FIX 3: Strip the ANSI color codes so your DB stays clean!
                        string cleanErrorMessage = System.Text.RegularExpressions.Regex.Replace(ex.Message, @"\x1B\[[^@-~]*[@-~]", "");

                        await _graphHelper.PatchVertexAsync("TableKpi", kpi.Key, new
                        {
                            IsTested = true,
                            IsValid = false,
                            ValidationErrors = new List<string> { cleanErrorMessage },
                            LastTestedAt = DateTime.UtcNow
                        });

                        Console.WriteLine($"Error processing KPI {kpi.Key}: {cleanErrorMessage}");
                    }
                }

                Console.WriteLine($"KpiValidationJob iteration ended at {DateTime.UtcNow:O}");

                await Task.Delay(TimeSpan.FromMinutes(30), stoppingToken);
            }

            Console.WriteLine("KpiValidationJob stopped.");
        }


        private Dictionary<string, List<string>> MapToSqlGlotSchema(TableWithColumnsDto? tableWithColumns, string sqlGlotDialect)
        {
            if (tableWithColumns?.Table == null || tableWithColumns.Columns == null)
                return new Dictionary<string, List<string>>();

            // Build the FQN EXACTLY the way KpiGeneratorAgent did when it wrote kpi.Sql,
            // so the schema key matches the table reference already embedded in the query.
            // (Each dialect provider applies its own conditional catalog/schema quoting —
            // e.g. Postgres omits the catalog — so we must not hand-rebuild it here.)
            var unifiedTable = UnifiedConverter.FromGraph(tableWithColumns);
            string fqnKey = _dialectFactory.GetProviderForKpiDialect(sqlGlotDialect).GetQualifiedTableName(unifiedTable);

            var columnNames = tableWithColumns.Columns.Select(c => c.Name).ToList();

            return new Dictionary<string, List<string>>
            {
                [fqnKey] = columnNames
            };
        }
    }


}
