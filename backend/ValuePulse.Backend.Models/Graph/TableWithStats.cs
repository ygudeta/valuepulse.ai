namespace ValuePulse.Backend.Models.Graph
{
    public class TableWithStats
    {
        public TableVertex Table { get; set; }
        public TableStatsVertex? Stats { get; set; }
        public int ColumnCount { get; set; }
    }


}
