namespace ValuePulse.Backend.Models.API.BI
{
    // Base class to allow the list to hold mixed types
    public abstract class UiFilterBase
    {
        public string Id { get; set; }
        public string Type { get; set; }
        public string Label { get; set; }
        public string Note { get; set; }
    }

    public class UiFilterSelect : UiFilterBase
    {
        public UiFilterSelect() => Type = "select"; // Force type

        public string Mode { get; set; } = "multi"; // Default to multi per your TS fallback preference
        public List<UiFilterOption> Options { get; set; } = new List<UiFilterOption>();
    }

    public class UiFilterOption
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string Color { get; set; } // Optional: "primary", "danger", etc.
    }

    // Included for completeness based on your TS, even if not used immediately
    public class UiFilterRange : UiFilterBase
    {
        public UiFilterRange() => Type = "range";
        public double? Step { get; set; }
        public string Mode { get; set; } = "number"; // "number" | "date"
        public object Min { get; set; } // number or DateTime
        public object Max { get; set; }
    }

    public class UiFilterDate : UiFilterBase
    {
        public UiFilterDate() => Type = "date";
        public DateTime? Min { get; set; }
        public DateTime? Max { get; set; }
    }
}