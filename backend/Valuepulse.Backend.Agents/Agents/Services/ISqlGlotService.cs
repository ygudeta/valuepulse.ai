using System.Threading.Tasks;

namespace Valuepulse.Backend.Agents.Services
{
    public class ValidationResult
    {
        public bool IsValid { get; set; }
        public string ErrorMessage { get; set; }
    }

    /// <summary>
    /// Defines an interface for a service that can parse and validate SQL queries
    /// for syntactical correctness against a specific dialect.
    /// </summary>
    public interface ISqlGlotService
    {
        /// <summary>
        /// Validates the syntax of a given SQL query.
        /// </summary>
        /// <param name="sql">The SQL query to validate.</param>
        /// <param name="dialect">The SQL dialect (e.g., 'mysql', 'postgres').</param>
        /// <returns>A ValidationResult indicating if the query is valid and providing an error message if not.</returns>
        Task<ValidationResult> ValidateSqlAsync(string sql, string dialect);
    }

    /// <summary>
    /// A placeholder implementation of the ISqlGlotService.
    /// Replace this with your actual implementation that calls the SqlGlot library.
    /// </summary>
    public class MockSqlGlotService : ISqlGlotService
    {
        public Task<ValidationResult> ValidateSqlAsync(string sql, string dialect)
        {
            // In a real implementation, you would call your SqlGlot library here.
            // For now, we will assume basic validation.
            if (string.IsNullOrWhiteSpace(sql) || !sql.Trim().ToUpper().StartsWith("SELECT"))
            {
                return Task.FromResult(new ValidationResult { IsValid = false, ErrorMessage = "Invalid SQL syntax: Query must be a SELECT statement." });
            }

            return Task.FromResult(new ValidationResult { IsValid = true });
        }
    }
}
