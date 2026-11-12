namespace ValuePulse.Backend.Models.API.Lineage
{
    public class LineageGraph
    {
        public LineageGraph()
        {
            Sources = new List<LineageEntity>();
            Targets= new List<LineageEntity>();
        }
        public LineageEntity Base { get; set; }
        public List<LineageEntity> Sources { get; set; }
        public List<LineageEntity> Targets { get; set; }
    } 
}
