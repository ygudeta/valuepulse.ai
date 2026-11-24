namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents a Key Performance Indicator (KPI).
    /// </summary>
    public class Kpi
    {
        public string Label { get; set; }
        /// <summary>Numeric or formatted string (e.g. counts vs "75K") for JSON flexibility.</summary>
        public object Value { get; set; }
    }




}
