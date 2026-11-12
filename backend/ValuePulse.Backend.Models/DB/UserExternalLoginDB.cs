using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB
{
    /// <summary>
    /// Links a <see cref="UserDB"/> to an external identity provider (e.g. Google <c>sub</c>).
    /// </summary>
    public class UserExternalLoginDB
    {
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }

        public DateTime CreatedDate { get; set; }

        [Required]
        public long UserId { get; set; }

        /// <summary>E.g. <c>google</c>.</summary>
        [Required]
        [MaxLength(32)]
        public string Provider { get; set; } = string.Empty;

        /// <summary>Provider-specific stable account id (e.g. Google OIDC <c>sub</c>).</summary>
        [Required]
        [MaxLength(256)]
        public string ProviderKey { get; set; } = string.Empty;

        [ForeignKey(nameof(UserId))]
        public UserDB? User { get; set; }
    }
}
