using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.API.Settings; // For ConnectionFullAuth

namespace ValuePulse.Backend.Models.DB
{
    public class ConnectionDB : IBase
    {
        public ConnectionDB()
        {
            CreatedDate = DateTime.Now;
        }

        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }
        public DateTime CreatedDate { get; set; }
        public long CompanyId { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }
        public string Status { get; set; }
        public string Note { get; set; }
        public string PlatformName { get; set; }  

        [Column(TypeName = "jsonb")]
        public ResourceDetailPost Resource { get; set; }

        [Column(TypeName = "jsonb")]
        public ConnectionFullAuth Auth { get; set; }

        public long? OwnerId { get; set; }

        [ForeignKey("CompanyId")]
        public CompanyDB? Company { get; set; }

        [ForeignKey("OwnerId")]
        public UserDB? Owner { get; set; }
    }
} 