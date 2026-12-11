using System.Text.Json;

namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents a chart with its configuration (ECharts option tree).
    /// </summary>
    public class Chart
    {
        public object Id { get; set; }
        public string Type { get; set; }
        public string Name { get; set; }
        public JsonElement Option { get; set; }
    }





}
