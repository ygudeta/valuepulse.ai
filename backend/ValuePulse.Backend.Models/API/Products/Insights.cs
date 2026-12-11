namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents a collection of insights including SLAs, KPIs, and charts.
    /// Based on TypeProducts.Insights.
    /// </summary>
    public class Insights
    {
        public double Sla { get; set; }
        public List<Kpi> Kpis { get; set; }
        public List<Metric> Metrics { get; set; }
        public List<Chart> Charts { get; set; }
    }




}
