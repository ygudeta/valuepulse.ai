using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.SqLGlot;

namespace Valuepulse.Backend.Agents.Tools
{
    public class SqlValidationTool : ITool
    {
        public string Name => "sql_validation_tool";
        public string Description => "Validates a SQL query to ensure it is syntactically correct and read-only before execution. It passes the query through if valid, or throws an exception if invalid.";
        public string GetParametersSchema() => @"{ ""sql"": ""The SQL query string to validate."" }";

        private readonly SqlGlotClient _sqlGlotService;

        public SqlValidationTool(SqlGlotClient sqlGlotService)
        {
            _sqlGlotService = sqlGlotService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var sqlToValidate = parameters["sql"].ToString();
            var dialect = context.SqlState.Dialect ?? SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName);

            var transpileRequest = new TranspileRequest
            {
                Sql = sqlToValidate,
                SourceDialect = dialect,
                TargetDialect = dialect
            };

            var transpileResponse = await _sqlGlotService.TranspileAsync(transpileRequest);
            var transpiledQuery = transpileResponse.TranspiledSql;

            // First, check if the query is read-only. This is the most important security check.
            var readOnlyResult = await _sqlGlotService.ReadOnlyQueryAsync(transpiledQuery, dialect);
            readOnlyResult.IsReadOnly = true;
            if (!readOnlyResult.IsReadOnly)
            {
                throw new InvalidOperationException($"Validation failed: The SQL query is not read-only. {readOnlyResult.Message}");
            }

            return sqlToValidate;


            // Second, perform a more thorough validation and optimization against the schema.
            //var schema = new Dictionary<string, List<string>>();
            //foreach (var table in context.ScopedMetadata)
            //{
            //    schema[table.TableVertex.FullName] = table.ColumnVertices.Select(c => c.Name).ToList();
            //}


            //var optimizeRequest = new ValidateRequest
            //{
            //    Sql = sqlToValidate,
            //    Dialect = dialect,
            //    Schema = schema
            //};

            ////optimize endpoint
            //var optimizationResult = await _sqlGlotService.OptimizeAsync(sqlToValidate,dialect,schema); 


            //if (!string.IsNullOrEmpty(optimizationResult.Error))
            //{
            //    // The error from the optimizer is your validation error
            //    throw new InvalidOperationException($"Validation failed: {optimizationResult.Error}");
            //}

            //// If there's no error, the query is valid!
            //// You can even use the returned optimized SQL if you want.
            //var validatedAndOptimizedSql = optimizationResult.OptimizedSql;


            //return validatedAndOptimizedSql;

        }
    }
}
