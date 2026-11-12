using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors
{
    class DBMetaDataProvider
    {
    }
    public interface IDatabaseMetadataProvider
    {
        Task<List<DatabaseSchema>> GetSchemasAsync();
        Task<List<DatabaseTable>> GetTablesAsync(string schema);
        Task<List<DatabaseColumn>> GetColumnsAsync(string schema, string table);
        Task<List<DatabaseConstraint>> GetConstraintsAsync(string schema, string table);
        Task<List<string>> GetPrimaryKeysAsync(string schema, string table);
    }

    public class DatabaseSchema
    {
        public string Name { get; set; }
    }

    public class DatabaseTable
    {
        public string Schema { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }
    }

    public class DatabaseColumn
    {
        public string Name { get; set; }
        public string DataType { get; set; }
        public bool IsNullable { get; set; }
        public int? OrdinalPosition { get; set; }
        public int? MaxLength { get; set; }
    }

    public class DatabaseConstraint
    {
        public string Name { get; set; }
        public string Type { get; set; } // PRIMARY KEY, FOREIGN KEY, etc.
        public List<string> Columns { get; set; }
    }

    // Example of a PostgreSQL implementation:
    public class PostgresMetadataProvider : IDatabaseMetadataProvider
    {
        private readonly InfoSchemaDbContext _context;

        public PostgresMetadataProvider(InfoSchemaDbContext context)
        {
            _context = context;
        }

        public async Task<List<DatabaseSchema>> GetSchemasAsync()
        {
            var schemas = await _context.Database
                .SqlQueryRaw<string>("SELECT schema_name FROM information_schema.schemata")
                .ToListAsync();

            return schemas.Select(s => new DatabaseSchema { Name = s }).ToList();
        }

        public async Task<List<DatabaseTable>> GetTablesAsync(string schema)
        {
            var tables = await _context.Tables
                .Where(t => t.table_schema == schema)
                .ToListAsync();

            return tables.Select(t => new DatabaseTable
            {
                Schema = t.table_schema,
                Name = t.table_name,
                Type = t.table_type
            }).ToList();
        }

        public async Task<List<DatabaseColumn>> GetColumnsAsync(string schema, string table)
        {
            var columns = await _context.Columns
                .Where(c => c.table_schema == schema && c.table_name == table)
                .ToListAsync();

            return columns.Select(c => new DatabaseColumn
            {
                Name = c.column_name,
                DataType = c.data_type,
                IsNullable = c.is_nullable == "YES",
                OrdinalPosition = c.ordinal_position,
                MaxLength = c.character_maximum_length
            }).ToList();
        }

        public async Task<List<DatabaseConstraint>> GetConstraintsAsync(string schema, string table)
        {
            var constraints = await _context.TableConstraints
                .Where(tc => tc.table_schema == schema && tc.table_name == table)
                .ToListAsync();

            var result = new List<DatabaseConstraint>();

            foreach (var constraint in constraints)
            {
                var columns = await _context.KeyColumnUsages
                    .Where(k => k.constraint_name == constraint.constraint_name && k.table_schema == schema)
                    .OrderBy(k => k.ordinal_position)
                    .Select(k => k.column_name)
                    .ToListAsync();

                result.Add(new DatabaseConstraint
                {
                    Name = constraint.constraint_name,
                    Type = constraint.constraint_type,
                    Columns = columns
                });
            }

            return result;
        }

        public async Task<List<string>> GetPrimaryKeysAsync(string schema, string table)
        {
            var pk = await _context.TableConstraints
                .FirstOrDefaultAsync(tc => tc.constraint_type == "PRIMARY KEY" && tc.table_schema == schema && tc.table_name == table);

            if (pk == null) return new List<string>();

            return await _context.KeyColumnUsages
                                                .Where(k => k.constraint_name == pk.constraint_name && k.table_schema == schema)
                                                .OrderBy(k => k.ordinal_position)
                                                .Select(k => k.column_name)
                                                .ToListAsync();
        }
    }

}
