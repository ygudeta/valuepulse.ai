using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Model.SnowFlake
{
    public class SnowflakeMetadataDbContext : DbContext
    {
        private string _connectionString;

        public SnowflakeMetadataDbContext(string connectionString)
        {
            _connectionString = connectionString;
        }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            //optionsBuilder.UseSqlite(_connectionString);
        }

        public DbSet<SnowflakeTable> SnowflakeTables { get; set; }
        public DbSet<SnowflakeColumn> SnowflakeColumns { get; set; }
        public DbSet<SnowflakeConstraint> SnowflakeConstraints { get; set; }
    }
}
