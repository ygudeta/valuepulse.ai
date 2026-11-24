using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.Models.DB
{



    public class ExplorerDb : IBase
    {
        public ExplorerDb()
        {
            CreatedDate = DateTime.UtcNow;
        }
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

        [Required]
        [MaxLength(255)]
        public string Name { get; set; }

        [Column(TypeName = "text")]
        public string? Note { get; set; }

        public bool Pinned { get; set; }

        [Required]
        [Column(TypeName = "text")]
        public string Input { get; set; }

        [Column(TypeName = "jsonb")]
        public ExplorerSemanticData? Semantic { get; set; }

        /// <summary>The Explorer grid's steps on this query (formulas, lookups, AI columns, filters, grouping, formats), as JSON.</summary>
        [Column(TypeName = "jsonb")]
        public string? Grid { get; set; }

        /// <summary>Composable engine key the query runs on (Trino / Spark / DuckDB over an Iceberg REST catalog); null = compute pushdown.</summary>
        [MaxLength(64)]
        public string? Engine { get; set; }

        // Source Information
        [Required]
        [MaxLength(50)]
        public string SourceFrom { get; set; }

        [Required]
        public string SourceEntity { get; set; }


        // Foreign Keys
        public long CompanyId { get; set; }
        public CompanyDB? Company { get; set; }

        public long? OwnerId { get; set; }
        public UserDB? Owner { get; set; }

    }

    public class ExplorerSemanticData
    {
        [JsonPropertyName("dimensions")]
        public List<Dimension> Dimensions { get; set; } = new();

        [JsonPropertyName("measures")]
        public List<Measure> Measures { get; set; } = new();

        [JsonPropertyName("columns")]
        public List<Dimension> Columns { get; set; } = new();
    }
}
