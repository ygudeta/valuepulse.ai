using ValuePulse.Backend.Models.API.Enum;

namespace ValuePulse.Backend.Models.API.Lineage
{
    public class LineageEntity
    {
        public string Id { get; set; }
        public bool Expand { get; set; }
        public string Type { get; set; }
        public PlatformLight Platform { get; set; }
        public LineageEntityDetails Entity { get; set; }
    }



}
