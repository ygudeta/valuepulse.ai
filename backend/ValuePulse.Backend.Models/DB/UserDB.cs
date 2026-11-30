using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB
{
    public class UserDB : IBase
    {
        public UserDB()
        {
            CreatedDate = DateTime.Now;
        }

        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }
        public DateTime CreatedDate { get; set; }
        public long CompanyId { get; set; }
        public string Name { get; set; }
        public string? Image { get; set; } // This should store the full URL
        public string Email { get; set; }
        public string Status { get; set; }
        public string? ImageFileName { get; set; }
        public string? DepartmentId { get; set; }
        public long? OwnerId { get; set; }
        public long RoleId { get; set; }
        /// <summary>"person" (signs in) or "service" (an integration: signs in only with client credentials, at /oauth/token).</summary>
        public string Kind { get; set; } = "person";

        [ForeignKey("CompanyId")]
        public CompanyDB? Company { get; set; }

        [ForeignKey("RoleId")]
        public RoleDB? Role { get; set; }

        [ForeignKey("OwnerId")]
        public UserDB? Owner { get; set; }

        public ICollection<UserExternalLoginDB>? ExternalLogins { get; set; }
    }
} 