namespace ValuePulse.Backend.API.Services.DecisionIq;

/// <summary>
/// Where each column of a template's result tables comes from, as "dataset.field" of the template's inputs:
/// a plain entry is copied from that field; "~" marks a value the solver computed from those fields (several
/// separated by commas). Columns not listed are the solver's own decisions (actions, optimized values).
/// Resolved through the run's bindings to the actual source table and column.
/// </summary>
public static class DecisionIqProvenance
{
    private static readonly Dictionary<string, Dictionary<string, Dictionary<string, string>>> Map = new()
    {
        ["shift_scheduling"] = new()
        {
            ["roster"] = new()
            {
                ["date"] = "demand.date", ["location"] = "employees.location", ["role"] = "employees.role", ["employee"] = "employees.name",
                ["shift"] = "shifts.name", ["start"] = "~shifts.start_hour", ["end"] = "~shifts.end_hour", ["hours"] = "~shifts.paid_hours",
                ["cost"] = "~employees.wage,shifts.paid_hours", ["baseline_shift"] = "~shifts.name",
            },
            ["gaps"] = new()
            {
                ["location"] = "demand.location", ["role"] = "demand.role", ["date"] = "demand.date", ["hour"] = "~demand.hour",
                ["required"] = "demand.required", ["baseline_short"] = "~demand.required", ["optimized_short"] = "~demand.required",
            },
            ["people"] = new()
            {
                ["employee"] = "employees.name", ["location"] = "employees.location", ["role"] = "employees.role", ["wage"] = "employees.wage",
                ["min_hours"] = "employees.min_hours", ["max_hours"] = "employees.max_hours",
                ["baseline_hours"] = "~shifts.paid_hours", ["optimized_hours"] = "~shifts.paid_hours",
            },
        },
        ["crew_recovery"] = new()
        {
            ["plan"] = new()
            {
                ["pilot"] = "crew.name", ["seat"] = "~assignments.position", ["flights"] = "~flights.number", ["covers"] = "~flights.number",
                ["report"] = "~flights.departure", ["release"] = "~flights.arrival", ["duty_h"] = "~flights.departure,flights.arrival",
                ["flight_h"] = "~flights.block_minutes", ["cost"] = "~crew.hourly_pay,policy.reserve_cost,policy.reassign_cost",
            },
            ["seats"] = new()
            {
                ["flight"] = "flights.number", ["route"] = "~flights.origin,flights.destination", ["departure"] = "flights.departure",
                ["seat"] = "assignments.position",
            },
        },
        ["supply_network"] = new()
        {
            ["production"] = new()
            {
                ["plant"] = "plants.name", ["product"] = "products.name", ["capacity"] = "~capabilities.max_units,disruptions.loss_pct",
                ["planned"] = "~capabilities.max_units", ["utilization"] = "~capabilities.max_units",
            },
            ["flows"] = new() { ["from"] = "~plants.name,dcs.name", ["to"] = "~dcs.name,markets.name" },
            ["unmet"] = new()
            {
                ["market"] = "markets.name", ["product"] = "products.name", ["demand"] = "demand.units", ["penalty"] = "demand.penalty",
                ["baseline_unmet"] = "~demand.units", ["optimized_unmet"] = "~demand.units",
            },
            ["disruptions"] = new() { ["where"] = "~plants.name,dcs.name", ["loss"] = "disruptions.loss_pct" },
        },
        ["aircraft_recovery"] = new()
        {
            ["decisions"] = new()
            {
                ["flight"] = "flights.number", ["origin"] = "flights.origin", ["destination"] = "flights.destination",
                ["scheduled"] = "flights.departure", ["passengers"] = "flights.passengers", ["planned_tail"] = "flights.aircraft",
                ["tail"] = "~aircraft.id", ["type"] = "~aircraft.fleet_type", ["cost"] = "~policy.delay_cost,policy.cancel_cost,policy.swap_cost",
            },
            ["disruptions"] = new() { ["where"] = "~disruptions.aircraft,disruptions.airport" },
        },
    };

    /// <summary>(dataset, field, derived) pairs a result column comes from.</summary>
    public static IEnumerable<(string Dataset, string Field, bool Derived)> Of(string template, string table, string column)
    {
        if (!Map.TryGetValue(template, out var tables) || !tables.TryGetValue(table, out var cols) || !cols.TryGetValue(column, out var spec)) yield break;
        var derived = spec.StartsWith('~');
        foreach (var part in spec.TrimStart('~').Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var dot = part.IndexOf('.');
            if (dot > 0) yield return (part[..dot], part[(dot + 1)..], derived);
        }
    }
}
