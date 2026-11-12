using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB;

public class ResourceGrantPermissionDb
{
    public Guid GrantId { get; set; }

    [ForeignKey(nameof(GrantId))]
    public ResourceGrantDb? Grant { get; set; }

    [Required, MaxLength(128)]
    public string PermissionKey { get; set; } = "";
}
