namespace ValuePulse.Backend.Models.Graph
{
    public class TableHierarchy
    {
        public TableVertex Table { get; set; }
        public IEnumerable<ColumnVertex> Columns { get; set; }
        public TableStatsVertex? Stats { get; set; }
    }

}
