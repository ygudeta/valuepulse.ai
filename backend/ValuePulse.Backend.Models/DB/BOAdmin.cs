using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB
{
    public class BOAdmin
    {
        public BOAdmin()
        {
            CreatedDate = DateTime.UtcNow;
        }

        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public Guid Id { get; set; }

        public DateTime CreatedDate { get; set; }

        public string Status { get; set; } = "active";

        public string Name { get; set; } = string.Empty;

        public string Email { get; set; } = string.Empty;

        public string Phone { get; set; } = string.Empty;

        public string? Note { get; set; }

        public Guid? OwnerId { get; set; }

        [ForeignKey("OwnerId")]
        public BOAdmin? Owner { get; set; }
    }
}
