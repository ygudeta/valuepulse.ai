using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB;

public class ResourceGrantPrincipalDb
{
    public Guid GrantId { get; set; }

    [ForeignKey(nameof(GrantId))]
    public ResourceGrantDb? Grant { get; set; }

    /// <summary><c>user</c>, <c>role</c>, <c>department</c>.</summary>
    [Required, MaxLength(32)]
    public string PrincipalKind { get; set; } = "";

    public long PrincipalId { get; set; }
}
