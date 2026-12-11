using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;

namespace ValuePulse.Backend.Models.DB
{
    public class RoleDB : IBase
    {
        public RoleDB()
        {
            CreatedDate = DateTime.Now;
        }

        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }
        public DateTime CreatedDate { get; set; }
        public long CompanyId { get; set; }
        public string Name { get; set; }
        public string Status { get; set; }
        public string Note { get; set; }

        [Column(TypeName = "jsonb")]
        public Dictionary<string, List<string>> Scopes { get; set; }

        public long? OwnerId { get; set; }

        [ForeignKey("CompanyId")]
        public CompanyDB? Company { get; set; }

        [ForeignKey("OwnerId")]
        public UserDB? Owner { get; set; }
    }
} 