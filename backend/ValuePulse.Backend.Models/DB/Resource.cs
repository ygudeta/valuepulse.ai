using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Resources;

namespace ValuePulse.Backend.Models.DB
{
    public class Resource : IBase
    {
        public Resource()
        {
            CreatedDate = DateTime.Now;

        }
        public long CompanyId { get; set; }
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }
        public DateTime CreatedDate { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; } 
        public long ConnectionId { get; set; } 
        [Column(TypeName = "jsonb")]
        public List<RepositoryItem> Repository { get; set; }
    }
}
