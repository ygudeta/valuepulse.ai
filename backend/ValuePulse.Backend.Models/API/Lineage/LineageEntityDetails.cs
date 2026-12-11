namespace ValuePulse.Backend.Models.API.Lineage
{
    public class LineageEntityDetails
    {
        public string Name { get; set; }
        public string Database { get; set; }
        public string Size { get; set; }
        public string Rows { get; set; }
        public List<LineageColumn> Columns { get; set; }
    } 

}
