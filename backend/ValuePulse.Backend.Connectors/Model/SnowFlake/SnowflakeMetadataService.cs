using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Model.SnowFlake
{
    public class SnowflakeMetadataService
    {
        private readonly SnowflakeMetadataDbContext _dbContext;

        public SnowflakeMetadataService(SnowflakeMetadataDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task GetTablesAsync()
        {
            var tables = await _dbContext.SnowflakeTables
                .FromSqlRaw("SELECT TABLE_CATALOG, TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, CREATED, LAST_ALTERED " +
                            "FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'your_schema'")
                .ToListAsync();

            foreach (var table in tables)
            {
                Console.WriteLine($"Table: {table.TableName}, Type: {table.TableType}");
            }
        }

        public async Task GetColumnsAsync()
        {
            var columns = await _dbContext.SnowflakeColumns
                .FromSqlRaw("SELECT TABLE_CATALOG, TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, DATA_TYPE, IS_NULLABLE, " +
                            "ORDINAL_POSITION, COLUMN_SIZE, NUMERIC_PRECISION, NUMERIC_SCALE, COLUMN_DEFAULT " +
                            "FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'your_schema' AND TABLE_NAME = 'your_table'")
                .ToListAsync();

            foreach (var column in columns)
            {
                Console.WriteLine($"Column: {column.ColumnName}, Data Type: {column.DataType}");
            }
        }

        public async Task GetConstraintsAsync()
        {
            var constraints = await _dbContext.SnowflakeConstraints
                .FromSqlRaw("SELECT CONSTRAINT_NAME, TABLE_NAME, CONSTRAINT_TYPE " +
                            "FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS WHERE TABLE_SCHEMA = 'your_schema'")
                .ToListAsync();

            foreach (var constraint in constraints)
            {
                Console.WriteLine($"Constraint: {constraint.ConstraintName}, Type: {constraint.ConstraintType}");
            }
        }
    }

}
