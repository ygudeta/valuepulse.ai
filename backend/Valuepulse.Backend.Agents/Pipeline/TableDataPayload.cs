using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Pipeline
{
    public class TableDataPayload
    {
        public List<string> Columns { get; set; }
        public List<List<object>> Rows { get; set; }
        public string Sql { get; set; }

        public TableDataPayload(QueryModel queryResult, string sql)
        {
            Columns = queryResult?.Output?.Columns.Data.Select(c => c.Name).ToList() ?? new List<string>();
            Rows = queryResult?.Output?.Rows?.Data ?? new List<List<object>>();
            Sql = sql;
        }
    }

     



}
