using Npgsql;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors
{
    public class PgMetadata
    {
        public void GetMetaData(string connectionString)
        {
            //var connectionString = "Host=localhost;Port=5432;Database=your_db;Username=your_user;Password=your_password";

            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();

            Console.WriteLine("📦 Tables:");
            var tablesCmd = new NpgsqlCommand(@"
            SELECT table_schema, table_name 
            FROM information_schema.tables 
            WHERE table_type='BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema')
            ORDER BY table_schema, table_name", connection);

            using (var reader = tablesCmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    Console.WriteLine($" - {reader["table_schema"]}.{reader["table_name"]}");
                }
            }

            Console.WriteLine("\n🧱 Columns:");
            var columnsCmd = new NpgsqlCommand(@"
            SELECT table_schema, table_name, column_name, data_type, is_nullable, character_maximum_length
            FROM information_schema.columns
            WHERE table_schema NOT IN ('pg_catalog', 'information_schema')
            ORDER BY table_schema, table_name, ordinal_position", connection);

            using (var reader = columnsCmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    Console.WriteLine($" - {reader["table_schema"]}.{reader["table_name"]}.{reader["column_name"]} " +
                                      $"({reader["data_type"]}, Nullable: {reader["is_nullable"]}, MaxLen: {reader["character_maximum_length"]})");
                }
            }

            Console.WriteLine("\n🔑 Primary Keys:");
            var pkCmd = new NpgsqlCommand(@"
            SELECT 
                kcu.table_schema,
                kcu.table_name,
                kcu.column_name
            FROM information_schema.table_constraints tc
            JOIN information_schema.key_column_usage kcu
                ON tc.constraint_name = kcu.constraint_name
                AND tc.table_schema = kcu.table_schema
            WHERE tc.constraint_type = 'PRIMARY KEY'
            ORDER BY kcu.table_schema, kcu.table_name, kcu.ordinal_position", connection);

            using (var reader = pkCmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    Console.WriteLine($" - {reader["table_schema"]}.{reader["table_name"]} PK: {reader["column_name"]}");
                }
            }

            Console.WriteLine("\n🔗 Foreign Keys:");
            var fkCmd = new NpgsqlCommand(@"
            SELECT
                tc.table_schema AS source_schema,
                tc.table_name AS source_table,
                kcu.column_name AS source_column,
                ccu.table_schema AS target_schema,
                ccu.table_name AS target_table,
                ccu.column_name AS target_column
            FROM information_schema.table_constraints AS tc
            JOIN information_schema.key_column_usage AS kcu
              ON tc.constraint_name = kcu.constraint_name
             AND tc.table_schema = kcu.table_schema
            JOIN information_schema.constraint_column_usage AS ccu
              ON ccu.constraint_name = tc.constraint_name
            WHERE tc.constraint_type = 'FOREIGN KEY'
            ORDER BY source_schema, source_table", connection);

            using (var reader = fkCmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    Console.WriteLine($" - {reader["source_table"]}.{reader["source_column"]} ➡ {reader["target_table"]}.{reader["target_column"]}");
                }
            }

            Console.WriteLine("\n✅ PostgreSQL metadata extraction complete.");
        }
    }
}
