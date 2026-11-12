using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.AI;

namespace ValuePulse.Backend.Connectors.Search
{
    public interface IOpenSearchService
    {
        /// <summary>
        /// Transforms and indexes a table and all its associated columns into OpenSearch.
        /// This method encapsulates the logic for creating separate table and column documents.
        /// </summary>
        /// <param name="dto">The DTO containing the table and column vertex data.</param>
        /// <param name="companyId">The ID of the tenant/company.</param>
        /// <param name="connectionId">The ID of the source connection.</param>
        /// <param name="tableKey">The unique key/ID for the table vertex (e.g., "Table/12345").</param>
        /// <param name="columnKeys">A dictionary mapping a column's full name to its unique key.</param>
        Task IndexTableMetadataAsync(
            TableEmbeddingDto dto,
            long companyId,
            string connectionId,
            string tableKey,
            Dictionary<string, string> columnKeys
        );

        /// <summary>
        /// Executes a raw DSL query against a specified OpenSearch index.
        /// </summary>
        /// <param name="indexName">The name of the index to search in.</param>
        /// <param name="dslQuery">The complete OpenSearch DSL query as a JSON string.</param>
        /// <returns>The search results as a raw JSON string.</returns>
        Task<SearchDataResult> SearchAsync(string indexName, string dslQuery);
    }

}
