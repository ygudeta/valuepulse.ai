using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.DB
{
    public class CompanyDB
    {
        public CompanyDB()
        {
            CreatedDate = DateTime.Now;
        }

        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }
        public DateTime CreatedDate { get; set; }
        public string Name { get; set; }
        public string Status { get; set; }
        public string Address { get; set; }
        public string Note { get; set; }
        public string Email { get; set; }
        public string Phone { get; set; }
        public string? Handle { get; set; }

        /// <summary>Industry key from DefaultDomains.Industries (e.g. "airlines"); drives suggested domains.</summary>
        public string? Industry { get; set; }

        [Column(TypeName = "jsonb")]
        public Payment? Payment { get; set; }

        [Column(TypeName = "jsonb")]
        public List<Department>? Departments { get; set; }

        // Foreign key to the User who owns the company
        public long? OwnerId { get; set; }
        [ForeignKey("OwnerId")]
        public UserDB? Owner { get; set; }
    }
} 