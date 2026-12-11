using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB;

public class AiProviderConfigurationDb : IBase
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
    public string ProviderId { get; set; } = "";
    public string Status { get; set; } = "configured";
    public DateTime? LastValidatedAt { get; set; }
    public long? OwnerId { get; set; }

    [Column(TypeName = "jsonb")]
    public Dictionary<string, string?> Settings { get; set; } = new();

    [ForeignKey("CompanyId")]
    public CompanyDB? Company { get; set; }

    [ForeignKey("OwnerId")]
    public UserDB? Owner { get; set; }
}
