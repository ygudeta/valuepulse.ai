using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.DB
{
    public class DepartmentDB : IBase
    {
        public DepartmentDB()
        {
            CreatedDate = DateTime.Now;

        }
        public long CompanyId { get; set; }
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }
        public DateTime CreatedDate { get; set; }

        public string Name { get; set; }

    }
}
