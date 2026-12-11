using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using System.Collections.Generic;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.API.Workflow;

namespace ValuePulse.Backend.Models.DB
{
    /// <summary>
    /// Represents a product entity in the database, capable of storing both "asset" and "360" kit types.
    /// </summary>
    public class ProductDB : IBase
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }
        public long CompanyId { get; set; }
        public CompanyDB Company { get; set; }
        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

        [Required]
        public string Name { get; set; }
        [Required]
        public string Kit { get; set; } // "asset" or "360"
        [Required]
        public string Status { get; set; }
        public string? Note { get; set; }
        public string? ChatContext { get; set; }

        public long OwnerId { get; set; }

        /// <summary>
        /// Who can find the product and read its documentation: null or "organization" = everyone in the company (its
        /// data still needs a data role, a grant or an approved request); "restricted" = only its owner, access managers
        /// and the people, roles and departments it's shared with (a grant).
        /// </summary>
        [System.ComponentModel.DataAnnotations.MaxLength(16)]
        public string? Audience { get; set; }

        /// <summary>
        /// How sensitive its data is, which sets the access defaults: null/"internal" (today's behaviour; groups tagged to
        /// its department with "read" get its data), "confidential" (docs for everyone, data only by grant or request,
        /// at most 30 days), "restricted" (only its department's groups and those it's shared with find it; data by
        /// request, at most 14 days).
        /// </summary>
        [System.ComponentModel.DataAnnotations.MaxLength(16)]
        public string? Sensitivity { get; set; }

        /// <summary>
        /// General access (Google Drive model): "company" = everyone whose role allows reading products can open it;
        /// "restricted" = only its owner and the people, teams and roles it's granted to (others can still find it and
        /// request access). Grants only add access. null = set before this existed: resolved lazily (≥1 grant →
        /// restricted, none → company); see GeneralAccess in Services/ResourceGrants.
        /// </summary>
        [System.ComponentModel.DataAnnotations.MaxLength(16)]
        public string? GeneralAccess { get; set; }
        public UserDB Owner { get; set; }
        public string? Department { get; set; }

        /// <summary>
        /// The Service Level Agreement percentage for the product.
        /// </summary>
        public double Sla { get; set; }

        /// <summary>
        /// The markdown content for the product's glossary.
        /// </summary>
        public string? Glossary { get; set; }

        // --- ASSET-SPECIFIC PROPERTIES ---
        public long? ConnectionId { get; set; }
        public ConnectionDB? Connection { get; set; }

        // --- 360-SPECIFIC PROPERTIES ---

        /// <summary> 
        /// Stores the list of Product IDs for "360" products. Will be NULL for "asset" products.
        /// </summary>
        public List<long>? Assets { get; set; }

        /// <summary> 
        /// Stores the list of Repo IDs for "360" products. Will be NULL for "asset" products.
        /// </summary>
        public string? RepositoryId { get; set; }

        // --- JSONB-BACKED PROPERTIES ---

        [Column(TypeName = "jsonb")]
        public string? ApprovalsJson { get; set; }

        [Column(TypeName = "jsonb")]
        public string? CustodiansJson { get; set; }

        [Column(TypeName = "jsonb")]
        public string? CertificationJson { get; set; }

        /// <summary>The glossary's versions, ownership and certification (see GlossaryGovernance).</summary>
        [Column(TypeName = "jsonb")]
        public string? GlossaryGovernanceJson { get; set; }

        /// <summary> 
        /// Stores the single RepositoryCompound object as JSON for "asset" products.
        /// Will be NULL for "360" products.
        /// </summary>
        [Column(TypeName = "jsonb")]
        public string? RepositoryJson { get; set; }

        // --- NOT MAPPED HELPERS ---

        /// <summary>
        /// Provides programmatic access to the list of Approvals. The controller is responsible
        /// for converting signatory IDs from the payload into full UserLight objects before saving.
        /// </summary>
        [NotMapped]
        public List<ProductApprovalPayload> Approvals
        {
            get => string.IsNullOrEmpty(ApprovalsJson) ? new List<ProductApprovalPayload>() : JsonSerializer.Deserialize<List<ProductApprovalPayload>>(ApprovalsJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            set => ApprovalsJson = JsonSerializer.Serialize(value);
        }

        /// <summary>
        /// Provides programmatic access to the list of Custodians. The controller is responsible
        /// for converting user IDs from the payload into full UserLight objects before saving.
        /// </summary>
        [NotMapped]
        public List<UserLight> Custodians
        {
            get => string.IsNullOrEmpty(CustodiansJson) ? new List<UserLight>() : JsonSerializer.Deserialize<List<UserLight>>(CustodiansJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            set => CustodiansJson = JsonSerializer.Serialize(value);
        }

        [NotMapped]
        public GlossaryGovernance GlossaryGovernance
        {
            get => string.IsNullOrEmpty(GlossaryGovernanceJson) ? new GlossaryGovernance() : JsonSerializer.Deserialize<GlossaryGovernance>(GlossaryGovernanceJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new GlossaryGovernance();
            set => GlossaryGovernanceJson = JsonSerializer.Serialize(value);
        }

        [NotMapped]
        public Certification Certification
        {
            get => string.IsNullOrEmpty(CertificationJson) ? null : JsonSerializer.Deserialize<Certification>(CertificationJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            set => CertificationJson = JsonSerializer.Serialize(value);
        }

        [NotMapped]
        public RepositoryCompound Repository
        {
            get => string.IsNullOrEmpty(RepositoryJson) ? null : JsonSerializer.Deserialize<RepositoryCompound>(RepositoryJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            set => RepositoryJson = JsonSerializer.Serialize(value);
        }
    }
}