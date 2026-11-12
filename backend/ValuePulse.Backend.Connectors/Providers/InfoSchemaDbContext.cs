using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors
{
    public class InfoSchemaDbContext : DbContext
    {
        private readonly string _connectionString;

        public InfoSchemaDbContext(string connectionString)
        {
            _connectionString = connectionString;
        }
        public DbSet<InformationSchemaSchema> Schemata { get; set; }
        public DbSet<InformationSchemaTable> Tables { get; set; }
        public DbSet<InformationSchemaColumn> Columns { get; set; }
        public DbSet<InformationSchemaTableConstraint> TableConstraints { get; set; }
        public DbSet<InformationSchemaKeyColumnUsage> KeyColumnUsages { get; set; }
        public DbSet<InformationSchemaReferentialConstraint> ReferentialConstraints { get; set; }
        public DbSet<InformationSchemaConstraintColumnUsage> ConstraintColumnUsages { get; set; }



        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.UseNpgsql(_connectionString); 
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<InformationSchemaTable>().HasNoKey().ToView("tables", "information_schema");
            modelBuilder.Entity<InformationSchemaColumn>().HasNoKey().ToView("columns", "information_schema");
            modelBuilder.Entity<InformationSchemaTableConstraint>().HasNoKey().ToView("table_constraints", "information_schema");
            modelBuilder.Entity<InformationSchemaKeyColumnUsage>().HasNoKey().ToView("key_column_usage", "information_schema");
            modelBuilder.Entity<InformationSchemaReferentialConstraint>().HasNoKey().ToView("referential_constraints", "information_schema");
            modelBuilder.Entity<InformationSchemaConstraintColumnUsage>().HasNoKey().ToView("constraint_column_usage", "information_schema");
            modelBuilder.Entity<InformationSchemaSchema>().HasNoKey().ToView("schemata", "information_schema").Property(s => s.SchemaName).HasColumnName("schema_name");


        }
    }

    [Keyless]
    [Table("tables", Schema = "information_schema")]
    public class InformationSchemaTable
    {
        public string table_catalog { get; set; }
        public string table_schema { get; set; }
        public string table_name { get; set; }
        public string table_type { get; set; }
    }

    [Keyless]
    [Table("columns", Schema = "information_schema")]
    public class InformationSchemaColumn
    {
        public string table_schema { get; set; }
        public string table_name { get; set; }
        public string column_name { get; set; }
        public int? ordinal_position { get; set; }
        public string data_type { get; set; }
        public string is_nullable { get; set; }
        public int? character_maximum_length { get; set; }
    }

    [Keyless]
    [Table("table_constraints", Schema = "information_schema")]
    public class InformationSchemaTableConstraint
    {
        public string constraint_catalog { get; set; }
        public string constraint_schema { get; set; }
        public string constraint_name { get; set; }
        public string table_schema { get; set; }
        public string table_name { get; set; }
        public string constraint_type { get; set; } // PRIMARY KEY, FOREIGN KEY, etc.
    }

    [Keyless]
    [Table("key_column_usage", Schema = "information_schema")]
    public class InformationSchemaKeyColumnUsage
    {
        public string constraint_name { get; set; }
        public string constraint_schema { get; set; }
        public string table_schema { get; set; }
        public string table_name { get; set; }
        public string column_name { get; set; }
        public int ordinal_position { get; set; }
    }

    [Keyless]
    [Table("referential_constraints", Schema = "information_schema")]
    public class InformationSchemaReferentialConstraint
    {
        public string constraint_name { get; set; }
        public string constraint_schema { get; set; }
        public string unique_constraint_name { get; set; }
        public string unique_constraint_schema { get; set; }
        public string match_option { get; set; }
        public string update_rule { get; set; }
        public string delete_rule { get; set; }
    }

     

    [Keyless]
    [Table("constraint_column_usage", Schema = "information_schema")]
    public class InformationSchemaConstraintColumnUsage
    {
        public string constraint_name { get; set; }
        public string table_schema { get; set; }
        public string table_name { get; set; }
        public string column_name { get; set; }
    }

    [Keyless]
    public class InformationSchemaSchema
    {
        public string SchemaName { get; set; }
    }
}
