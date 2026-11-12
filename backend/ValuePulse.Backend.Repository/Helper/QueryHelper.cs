using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.SqLGlot;

namespace ValuePulse.Backend.Repository.Helper
{
    public static class QueryHelper
    {
        //public enum SqlDialect
        //{
        //    PostgreSQL,
        //    MySQL,
        //    SQLServer,
        //    Oracle,
        //    Snowflake
        //}

        public static string AddPagination(string rawSql, int limit, int offset, SqlDialect dialect)
        {
            if (!rawSql.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Pagination can only be applied to SELECT statements.");

            var cleanedQuery = rawSql.Trim().TrimEnd(';');

            // Remove LIMIT/OFFSET/FETCH if already present
            cleanedQuery = Regex.Replace(cleanedQuery, @"\s+LIMIT\s+\d+(\s+OFFSET\s+\d+)?", "", RegexOptions.IgnoreCase);
            cleanedQuery = Regex.Replace(cleanedQuery, @"\s+OFFSET\s+\d+\s+ROWS?", "", RegexOptions.IgnoreCase);
            cleanedQuery = Regex.Replace(cleanedQuery, @"\s+FETCH\s+NEXT\s+\d+\s+ROWS\s+ONLY", "", RegexOptions.IgnoreCase);

            return dialect switch
            {
                SqlDialect.Postgres => $"{cleanedQuery} LIMIT {limit} OFFSET {offset}",
                SqlDialect.MySQL => $"{cleanedQuery} LIMIT {offset}, {limit}",
                SqlDialect.TSQL => $@"
            SELECT * FROM (
                SELECT *, ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS rn FROM (
                    {cleanedQuery}
                ) AS inner_query
            ) AS outer_query
            WHERE rn > {offset} AND rn <= {offset + limit}",
                SqlDialect.Oracle => $@"
            SELECT * FROM (
                SELECT inner_query.*, ROWNUM AS rn FROM (
                    {cleanedQuery}
                ) inner_query
                WHERE ROWNUM <= {offset + limit}
            )
            WHERE rn > {offset}",
                SqlDialect.Snowflake => $"{cleanedQuery} LIMIT {limit} OFFSET {offset}",
                SqlDialect.BigQuery => $"{cleanedQuery} LIMIT {limit} OFFSET {offset}",
                _ => throw new NotSupportedException($"SQL dialect {dialect} not supported.")
            };
        }
    }


}
