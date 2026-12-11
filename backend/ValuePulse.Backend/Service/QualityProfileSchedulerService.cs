using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    // QualityProfileSchedulerService.cs
    public class QualityProfileSchedulerService : BackgroundService
    {
        private readonly ILogger<QualityProfileSchedulerService> _logger;
        private readonly IServiceProvider _serviceProvider;



        public QualityProfileSchedulerService(ILogger<QualityProfileSchedulerService> logger, IServiceProvider serviceProvider)
        {
            _logger = logger;
            _serviceProvider = serviceProvider;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("QualityProfileSchedulerService started.");

            while (!stoppingToken.IsCancellationRequested)
            {
                using (var scope = _serviceProvider.CreateScope())
                {
                    var graphService = scope.ServiceProvider.GetRequiredService<ArangoGraphService>();
                    var queryGenerator = scope.ServiceProvider.GetRequiredService<ProfilingQueryGeneratorAgent>();
                    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                    try
                    {
                        var activeProfiles = await graphService.GetActiveQualityProfilesAsync();

                        foreach (var profile in activeProfiles)
                        {
                            //if (true)
                            if (IsScheduledToRun(profile))
                            {
                                _logger.LogInformation($"Profile '{profile.Name}' ({profile.Key}) is due. Creating profiling task.");
 
                                await CreateProfilingTaskForProfile(profile, graphService, queryGenerator, context);

                                profile.LastScheduledRunAt = DateTime.UtcNow;
                                await graphService.UpdateVertexAsync<QualityProfileRunVertex>("QualityProfileRun", profile.Key, profile);

                                //await graphService.UpdateVertexAsync(profile.Id, new { LastScheduledRunAt = DateTime.UtcNow });
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error in QualityProfileSchedulerService execution loop.");
                    }
                }
                await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
            }
        }

        //private bool IsScheduledToRun(QualityProfileRunVertex profile)
        //{
        //    if (profile.Schedule == null || string.IsNullOrEmpty(profile.Schedule.Cron)) return false;

        //    try
        //    {
        //        var cron = Cronos.CronExpression.Parse(profile.Schedule.Cron);
        //        var lastRun = profile.LastScheduledRunAt ?? DateTime.UtcNow.AddYears(-1);
        //        string timezoneId = profile.Schedule.Timezone;


        //        if (string.IsNullOrWhiteSpace(timezoneId))
        //        {
        //            timezoneId = "UTC";
        //        }
        //        var tz = TimeZoneInfo.FindSystemTimeZoneById(timezoneId);

        //        var nextRun = cron.GetNextOccurrence(lastRun, tz);
        //        return nextRun.HasValue && nextRun.Value <= DateTime.UtcNow;
        //    }
        //    catch (Exception ex)
        //    {
        //        _logger.LogError(ex, $"Invalid CRON expression for profile {profile.Key}: {profile.Schedule.Cron}");
        //        return false;
        //    }
        //}

        private bool IsScheduledToRun(QualityProfileRunVertex profile)
        {
            // 1. Validate the schedule and cron expression exist.
            if (ScheduleRules.IsInactive(ScheduleRules.Primary(ScheduleRules.ReadList(profile.Schedule, profile.Schedules))))
            {
                return false;
            }

            // 2. Convert a potential cron alias (e.g., "@hourly") into its standard format.
            string cronString = ConvertCronAlias(profile.Schedule.Cron);

            try
            {
                var cron = Cronos.CronExpression.Parse(cronString);

                // 3. Establish a timezone-safe "last run" time.
                var lastRunUtc = profile.LastScheduledRunAt ?? DateTime.UtcNow.AddYears(-1);

                // 4. Determine the correct timezone, defaulting to UTC.
                TimeZoneInfo tz;
                try
                {
                    tz = TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(profile.Schedule.Timezone) ? "UTC" : profile.Schedule.Timezone);
                }
                catch (TimeZoneNotFoundException)
                {
                    _logger.LogWarning($"Timezone '{profile.Schedule.Timezone}' not found for profile {profile.Key}. Defaulting to UTC.");
                    tz = TimeZoneInfo.FindSystemTimeZoneById("UTC");
                }

                // 5. Get the next occurrence in a timezone-aware manner using DateTimeOffset.
                var lastRunAsOffset = new DateTimeOffset(lastRunUtc, TimeSpan.Zero);
                var nextRun = cron.GetNextOccurrence(lastRunAsOffset, tz);

                // 6. Perform a safe, unambiguous comparison against the current UTC time.
                return nextRun.HasValue && nextRun.Value <= DateTimeOffset.UtcNow;
            }
            catch (Cronos.CronFormatException ex)
            {
                // Now this error will only trigger for truly invalid formats, not aliases.
                _logger.LogError(ex, $"Invalid CRON expression for profile {profile.Key}: '{profile.Schedule.Cron}' (resolved to '{cronString}')");
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"An unexpected error occurred while checking schedule for profile {profile.Key}.");
                return false;
            }
        }

        /// <summary>
        /// Converts common cron aliases into their standard 5-part cron format.
        /// If the input is not a known alias, it is returned unchanged.
        /// </summary>
        /// <param name="cronAlias">The cron string, which may be an alias like "@hourly".</param>
        /// <returns>A standard cron string.</returns>
        private string ConvertCronAlias(string cronAlias)
        {
            if (string.IsNullOrWhiteSpace(cronAlias) || !cronAlias.StartsWith("@"))
            {
                return cronAlias; // Not an alias, return as is.
            }

            // Using a case-insensitive dictionary for robustness
            var aliasMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "@hourly",   "0 * * * *" },
                { "@daily",    "0 0 * * *" },
                { "@weekly",   "0 0 * * 0" },
                { "@monthly",  "0 0 1 * *" },
                { "@yearly",   "0 0 1 1 *" },
                { "@annually", "0 0 1 1 *" }
            };

            return aliasMap.TryGetValue(cronAlias, out var standardCron) ? standardCron : cronAlias;
        }

        private async Task CreateProfilingTaskForProfile(QualityProfileRunVertex profile, ArangoGraphService graphService, ProfilingQueryGeneratorAgent queryGenerator, AppDbContext _context)
        {
            // 1. Find all columns linked to this profile via its rules
            var columns = await graphService.GetColumnsForProfileAsync(profile.Id);
            if (!columns.Any())
            {
                _logger.LogWarning($"Profile {profile.Name} has no columns with rules attached. Skipping.");
                return;
            }

            // 2. Get DB connection info by traversing up from one of the columns/table
            var table = await graphService.GetTableByIdAsync(profile.TargetTableId);
            var dbVertex = await graphService.GetDatabaseByTableIdAsync(profile.TargetTableId);


            var connection = await _context.Connections.FindAsync(long.Parse(dbVertex.ConnectionId));
            var dialect = SqlDialectMapper.MapPlatformToSqlDialect(connection.PlatformName);

            // 3. Create the UnifiedTable object for the query generator
            var unifiedTable = new UnifiedTable
            {
                Database = table.DataBaseName,
                Schema = table.SchemaName,
                Name = table.Name,
                Columns = columns.Select(c => new UnifiedColumn { Name = c.Name, DataType = c.DataType }).ToList()
            };


            var allActiveRules = new List<DQRuleVertex>();

            foreach (var col in columns)
            {
                // Reuse existing method to get rules per column
                var colRules = await graphService.GetRulesForColumnAsync(col.Id);

                // Optional: Filter for IsEnabled if your vertex has that property
                if (colRules != null)
                {
                    allActiveRules.AddRange(colRules.Where(r => r.IsEnabled));
                }
            }
            // 4. Generate the SQL
            string sql = queryGenerator.GenerateProfilingQuery(unifiedTable, dialect.ToString(), allActiveRules);

            // 5. Create and save the new ProfilingTask vertex
            var task = new ProfilingTaskVertex
            {
                ProfilingSql = sql,
                SqlDialect = dialect.ToString(),
                TargetTableId = profile.TargetTableId,
                TargetTableFullName = $"{table.DataBaseName}.{table.SchemaName}.{table.Name}",
                TriggeredByProfileId = profile.Id,
                Status = "Pending"
            };
            await graphService.CreateVertexAsync("ProfilingTask", task);
        }
    }
}
