using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB;

public class AiComponentModelSelectionDb : IBase
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
    public string ComponentId { get; set; } = "";
    public string ProviderId { get; set; } = "";
    public string ModelId { get; set; } = "";

    [Column(TypeName = "jsonb")]
    public Dictionary<string, object>? Settings { get; set; }

    [ForeignKey("CompanyId")]
    public CompanyDB? Company { get; set; }
}
