using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.DB
{
    public class EmailSubmission
    {
        public int Id { get; set; }
        public string Email { get; set; }
        public string UserAgent { get; set; }
        public string Platform { get; set; }
        public List<string> Languages { get; set; }
        public int ScreenWidth { get; set; }
        public int ScreenHeight { get; set; }
        public int OrientationAngle { get; set; }
        public string OrientationType { get; set; }
        public int PixelDepth { get; set; }
    }

}
