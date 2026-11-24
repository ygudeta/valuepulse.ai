using Dapper;
using Snowflake.Data.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Model.SnowFlake
{
    public class SnowflakeConnector
    {
        public void Connect()
        {
            string connectionString = "Account=<your_account>.snowflakecomputing.com;" +
                                  "User=<your_username>;" +
                                  "Password=<your_password>;" +
                                  "Warehouse=<your_warehouse>;" +
                                  "Database=<your_database>;" +
                                  "Schema=<your_schema>;";

            using (SnowflakeDbConnection conn = new SnowflakeDbConnection())
            {
                conn.ConnectionString = connectionString;

                try
                {
                    conn.Open();
                    Console.WriteLine("Connected to Snowflake!");

                    // Query to get all tables
                    var tablesQuery = "SELECT TABLE_CATALOG, TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, CREATED, LAST_ALTERED " +
                                      "FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'your_schema'";

                    var tables = conn.Query<SnowflakeTable>(tablesQuery).AsList();
                    foreach (var table in tables)
                    {
                        Console.WriteLine($"Table: {table.TableName}, Type: {table.TableType}");
                    }

                    // Query to get columns for a specific table
                    var columnsQuery = "SELECT TABLE_CATALOG, TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, DATA_TYPE, IS_NULLABLE, " +
                                       "ORDINAL_POSITION, COLUMN_SIZE, NUMERIC_PRECISION, NUMERIC_SCALE, COLUMN_DEFAULT " +
                                       "FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'your_schema' AND TABLE_NAME = 'your_table'";

                    var columns = conn.Query<SnowflakeColumn>(columnsQuery).AsList();
                    foreach (var column in columns)
                    {
                        Console.WriteLine($"Column: {column.ColumnName}, Data Type: {column.DataType}");
                    }

                    // Query to get table constraints
                    var constraintsQuery = "SELECT CONSTRAINT_NAME, TABLE_NAME, CONSTRAINT_TYPE " +
                                           "FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS WHERE TABLE_SCHEMA = 'your_schema'";

                    var constraints = conn.Query<SnowflakeConstraint>(constraintsQuery).AsList();
                    foreach (var constraint in constraints)
                    {
                        Console.WriteLine($"Constraint: {constraint.ConstraintName}, Type: {constraint.ConstraintType}");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error: {ex.Message}");
                }
            }
        }
    }
}
