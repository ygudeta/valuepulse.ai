using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore; 
using System.ComponentModel.DataAnnotations.Schema; 

namespace ValuePulse.Backend.Repository
{
   

    // Define a DbContext specifically for querying information_schema
    // Note: information_schema views are typically read-only for lineage/metadata purposes.
    public class InformationSchemaDbContext : DbContext
    {
        public InformationSchemaDbContext(DbContextOptions<InformationSchemaDbContext> options) : base(options) { }

        // Define DbSet properties for the information_schema views you want to query
        // These classes map to the structure of the views
        public DbSet<InformationSchemaTable> Tables { get; set; }
        public DbSet<InformationSchemaColumn> Columns { get; set; }
        public DbSet<InformationSchemaConstraint> Constraints { get; set; }
        public DbSet<InformationSchemaKeyColumnUsage> KeyColumnUsage { get; set; }
        public DbSet<InformationSchemaReferentialConstraint> ReferentialConstraints { get; set; }


        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // Configure the entity types to map to the information_schema views
            // Use HasNoKey() because these are views, not tables with primary keys you'd modify
            // Schema is explicitly set to "information_schema"
            modelBuilder.Entity<InformationSchemaTable>().ToView("tables", "information_schema").HasNoKey();
            modelBuilder.Entity<InformationSchemaColumn>().ToView("columns", "information_schema").HasNoKey();
            modelBuilder.Entity<InformationSchemaConstraint>().ToView("table_constraints", "information_schema").HasNoKey();
            modelBuilder.Entity<InformationSchemaKeyColumnUsage>().ToView("key_column_usage", "information_schema").HasNoKey();
            modelBuilder.Entity<InformationSchemaReferentialConstraint>().ToView("referential_constraints", "information_schema").HasNoKey();

            // Add configurations for other information_schema views if needed
            // modelBuilder.Entity<InformationSchemaView>().ToView("views", "information_schema").HasNoKey();
            // modelBuilder.Entity<InformationSchemaRoutine>().ToView("routines", "information_schema").HasNoKey();
        }
    }

    // Define simple classes to map to the information_schema views
    // Include properties for the columns you need
    [Table("tables", Schema = "information_schema")]
    public class InformationSchemaTable
    {
        // No primary key for views
        // Define properties matching the column names in the information_schema.tables view
        public string TableCatalog { get; set; } // Catalog name
        public string TableSchema { get; set; } // Schema name
        public string TableName { get; set; }   // Table name
        public string TableType { get; set; }   // e.g., 'BASE TABLE', 'VIEW'
    }

    [Table("columns", Schema = "information_schema")]
    public class InformationSchemaColumn
    {
        // No primary key for views
        // Define properties matching the column names in the information_schema.columns view
        public string TableCatalog { get; set; }
        public string TableSchema { get; set; }
        public string TableName { get; set; }
        public string ColumnName { get; set; }
        public int OrdinalPosition { get; set; }
        public string DataType { get; set; }
        public string IsNullable { get; set; } // 'YES' or 'NO'
                                               // Add more properties as needed, e.g., CharacterMaximumLength, NumericPrecision, etc.
    }

    [Table("table_constraints", Schema = "information_schema")]
    public class InformationSchemaConstraint
    {
        // No primary key for views
        public string ConstraintCatalog { get; set; }
        public string ConstraintSchema { get; set; }
        public string ConstraintName { get; set; }
        public string TableCatalog { get; set; }
        public string TableSchema { get; set; }
        public string TableName { get; set; }
        public string ConstraintType { get; set; } // e.g., 'PRIMARY KEY', 'FOREIGN KEY', 'UNIQUE', 'CHECK'
    }

    [Table("key_column_usage", Schema = "information_schema")]
    public class InformationSchemaKeyColumnUsage
    {
        // No primary key for views
        public string ConstraintCatalog { get; set; }
        public string ConstraintSchema { get; set; }
        public string ConstraintName { get; set; }
        public string TableCatalog { get; set; }
        public string TableSchema { get; set; }
        public string TableName { get; set; }
        public string ColumnName { get; set; }
        public int OrdinalPosition { get; set; } // Position of the column in the key
                                                 // For foreign keys, this view links constraints to columns involved
    }

    [Table("referential_constraints", Schema = "information_schema")]
    public class InformationSchemaReferentialConstraint
    {
        // No primary key for views
        public string ConstraintCatalog { get; set; }
        public string ConstraintSchema { get; set; }
        public string ConstraintName { get; set; } // Name of the foreign key constraint
        public string UniqueConstraintCatalog { get; set; }
        public string UniqueConstraintSchema { get; set; }
        public string UniqueConstraintName { get; set; } // Name of the referenced unique/primary key constraint
        public string DeleteRule { get; set; } // e.g., 'CASCADE', 'NO ACTION', 'RESTRICT', 'SET NULL', 'SET DEFAULT'
        public string UpdateRule { get; set; } // e.g., 'CASCADE', 'NO ACTION', 'RESTRICT', 'SET NULL', 'SET DEFAULT'
    }


    // Example Usage (requires Npgsql.EntityFrameworkCore.PostgreSQL NuGet package)
    /*
    public class Program
    {
        public static void Main(string[] args)
        {
            string postgresConnectionString = "Host=your_host;Port=your_port;Database=your_database;Username=your_username;Password=your_password;";

            var optionsBuilder = new DbContextOptionsBuilder<InformationSchemaDbContext>();
            optionsBuilder.UseNpgsql(postgresConnectionString);

            using (var context = new InformationSchemaDbContext(optionsBuilder.Options))
            {
                try
                {
                    // Query tables in a specific schema (e.g., 'public')
                    Console.WriteLine("Tables in 'public' schema:");
                    var tables = context.Tables
                                        .Where(t => t.TableSchema == "public" && t.TableType == "BASE TABLE")
                                        .ToList();

                    foreach (var table in tables)
                    {
                        Console.WriteLine($"- {table.TableName}");

                        // Query columns for this table
                        var columns = context.Columns
                                             .Where(c => c.TableSchema == table.TableSchema && c.TableName == table.TableName)
                                             .OrderBy(c => c.OrdinalPosition)
                                             .ToList();

                        Console.WriteLine("  Columns:");
                        foreach (var column in columns)
                        {
                            Console.WriteLine($"  - {column.ColumnName} ({column.DataType}, Nullable: {column.IsNullable})");
                        }

                        // Query constraints for this table
                         var constraints = context.Constraints
                                                 .Where(cn => cn.TableSchema == table.TableSchema && cn.TableName == table.TableName)
                                                 .ToList();

                         Console.WriteLine("  Constraints:");
                         foreach (var constraint in constraints)
                         {
                             Console.WriteLine($"  - {constraint.ConstraintName} ({constraint.ConstraintType})");
                         }

                         // You can join these queries to link foreign keys to referenced tables, etc.
                         // For example, finding foreign key relationships:
                         var foreignKeyUsages = context.KeyColumnUsage
                                                     .Where(kcu => kcu.TableSchema == table.TableSchema && kcu.TableName == table.TableName)
                                                     .Join(context.Constraints.Where(c => c.ConstraintType == "FOREIGN KEY"),
                                                           kcu => new { kcu.ConstraintCatalog, kcu.ConstraintSchema, kcu.ConstraintName },
                                                           c => new { c.ConstraintCatalog, c.ConstraintSchema, c.ConstraintName },
                                                           (kcu, c) => kcu)
                                                     .Join(context.ReferentialConstraints,
                                                           kcu => new { kcu.ConstraintCatalog, kcu.ConstraintSchema, kcu.ConstraintName },
                                                           rc => new { rc.ConstraintCatalog, rc.ConstraintSchema, rc.ConstraintName },
                                                           (kcu, rc) => new { kcu, rc })
                                                     .Join(context.KeyColumnUsage.Where(kcu => kcu.OrdinalPosition == 1), // Assuming single column primary keys for simplicity in join
                                                           combined => new { ConstraintCatalog = combined.rc.UniqueConstraintCatalog, ConstraintSchema = combined.rc.UniqueConstraintSchema, ConstraintName = combined.rc.UniqueConstraintName },
                                                           pkcu => new { pkcu.ConstraintCatalog, pkcu.ConstraintSchema, pkcu.ConstraintName },
                                                           (combined, pkcu) => new
                                                           {
                                                               ForeignKeyTable = combined.kcu.TableName,
                                                               ForeignKeyColumn = combined.kcu.ColumnName,
                                                               PrimaryKeyTable = pkcu.TableName,
                                                               PrimaryKeyColumn = pkcu.ColumnName,
                                                               ConstraintName = combined.kcu.ConstraintName
                                                           })
                                                     .ToList();

                         Console.WriteLine("  Foreign Key Relationships (This Table -> Referenced Table):");
                         foreach(var fk in foreignKeyUsages)
                         {
                             Console.WriteLine($"  - {fk.ForeignKeyTable}.{fk.ForeignKeyColumn} references {fk.PrimaryKeyTable}.{fk.PrimaryKeyColumn} (Constraint: {fk.ConstraintName})");
                         }

                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"An error occurred: {ex.Message}");
                }
            }
        }
    }
    */

}
