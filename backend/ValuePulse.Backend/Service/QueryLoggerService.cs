using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    public class QueryLoggerService
    {
        private readonly ArangoGraphService _graphService;
        private readonly SqlGlotClient _sqlGlotService;

        public QueryLoggerService(ArangoGraphService graphService, SqlGlotClient sqlGlotService)
        {
            _graphService = graphService;
            _sqlGlotService = sqlGlotService;
        }

        public async Task LogQueryAsync(QueryRequestModel request, QueryExecutionStats executionStats,
                                        string userId, string sessionId, QueryLogSource source, QueryContext context)
        {
            var queryType = await _sqlGlotService.DetermineQueryTypeAsync(request.Input, request.Dialect);

            //var normalizedSql = await _sqlGlotService.NormalizeSqlAsync(request.Sql, request.Dialect) ?? request.Sql;

            var logDoc = new QueryLogDocument
            {
                _key = Guid.NewGuid().ToString(),
                Timestamp = DateTimeOffset.UtcNow,
                UserId = userId,
                SessionId = sessionId,
                QueryText = request.Input,
                NormalizedQuery = request.Input,
                Dialect = request.Dialect,
                QueryType = queryType,
                Source = source,
                ExecutionStats = executionStats,
                Context = context,

                ProductId = request.ProductId,
                DatabaseId = request.DatabaseId,
                SchemaName = request.SchemaName,
                TableName = request.TableName,
                TableId = request.TableId,
            };

            var tableKey = await _graphService.CreateVertexAsync("QueryLog", logDoc); 
        }
    }

}
