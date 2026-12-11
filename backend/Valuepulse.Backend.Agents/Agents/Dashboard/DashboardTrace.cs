using System.Collections.Generic;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;

namespace Valuepulse.Backend.Agents.Agents.Dashboard
{
    /// <summary>
    /// Structured "how this dashboard was built" events for business users. Each is sent on ReceiveFlowState with
    /// status "trace" and one of these payloads as data; the BI builder renders them as a step list whose details
    /// show the business metrics (with formulas and where they are defined), glossary rules, ontology and plan.
    /// The model's own step-by-step notes still arrive as "info" steps and are kept out of the main view.
    /// </summary>
    public static class DashboardTrace
    {
        public const string Status = "trace";

        public static Task EmitAsync(OrchestrationContext context, string title, TraceStage stage) =>
            context.ReportProgressAsync(title, Status, stage);
    }

    /// <summary>Base payload: <c>stage</c> is request | data | definitions | model | plan | results.</summary>
    public class TraceStage
    {
        public string Stage { get; set; }
        /// <summary>One plain-language sentence shown in the collapsed step.</summary>
        public string Summary { get; set; }
    }

    public class TraceRequest : TraceStage
    {
        public string Goal { get; set; }
        public string Audience { get; set; }
        public string Metric { get; set; }
        public List<string> Breakdowns { get; set; } = new();
        public string Period { get; set; }
        public bool PeriodAssumed { get; set; }
        public List<string> Filters { get; set; } = new();
        public List<string> Assumptions { get; set; } = new();
    }

    public class TraceSource
    {
        public string Name { get; set; }
        public string Entity { get; set; }
        public string TableId { get; set; }
    }

    public class TraceData : TraceStage
    {
        public int Used { get; set; }
        public int Available { get; set; }
        public List<TraceSource> Sources { get; set; } = new();
        public int BusinessMetrics { get; set; }
        public int WithFormula { get; set; }
        public int Glossaries { get; set; }
        public string Ontology { get; set; }
    }

    public class TraceMetric
    {
        public string Name { get; set; }
        /// <summary>business | semantic | composed</summary>
        public string Kind { get; set; }
        /// <summary>Where the definition lives, e.g. "Glossary + saved KPI (tested)", "Semantic layer", "Composed by AI".</summary>
        public string Source { get; set; }
        public string Meaning { get; set; }
        public string Formula { get; set; }
        public string Table { get; set; }
        public List<string> UsedIn { get; set; } = new();
    }

    public class TraceConflict
    {
        public string Metric { get; set; }
        public string Used { get; set; }
        public string Other { get; set; }
        public string OtherName { get; set; }
        public string OtherFormula { get; set; }
    }

    public class TraceRule
    {
        public string Table { get; set; }
        public string Text { get; set; }
    }

    public class TraceDefinitions : TraceStage
    {
        public List<TraceMetric> Metrics { get; set; } = new();
        public List<TraceRule> Rules { get; set; } = new();
        public List<TraceConflict> Conflicts { get; set; } = new();
    }

    public class TraceEntity
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string Table { get; set; }
        /// <summary>True when the dashboard reads this entity's table; false for a directly related one.</summary>
        public bool Used { get; set; }
    }

    public class TraceRelationship
    {
        public string From { get; set; }
        public string Verb { get; set; }
        public string To { get; set; }
        public string Cardinality { get; set; }
        public string Description { get; set; }
    }

    public class TraceModel : TraceStage
    {
        /// <summary>Product whose ontology this is; the UI draws it with the product's own ontology view.</summary>
        public long? ProductId { get; set; }
        /// <summary>Its name, for the step title ("Mapped to your Airline 360 ontology").</summary>
        public string? ProductName { get; set; }
        public string Status { get; set; }
        public bool Certified { get; set; }
        public string Domain { get; set; }
        public List<TraceEntity> Entities { get; set; } = new();
        public List<TraceRelationship> Relationships { get; set; } = new();
    }

    public class TraceWidget
    {
        public string Title { get; set; }
        public List<string> Metrics { get; set; } = new();
        public List<string> Breakdowns { get; set; } = new();
    }

    public class TraceSection
    {
        public string Name { get; set; }
        public List<TraceWidget> Widgets { get; set; } = new();
    }

    public class TracePlan : TraceStage
    {
        public List<TraceSection> Sections { get; set; } = new();
    }

    public class TraceSkipped
    {
        public string Title { get; set; }
        public string Reason { get; set; }
    }

    public class TraceResults : TraceStage
    {
        public int Built { get; set; }
        public int Planned { get; set; }
        public int Fixed { get; set; }
        public List<TraceSkipped> Skipped { get; set; } = new();
    }
}

namespace Valuepulse.Backend.Agents.Agents.Dashboard
{
    /// <summary>"Rebuilt from your Power BI report": each source visual, the widget that rebuilds it and how its fields map.</summary>
    public class TraceMigration : TraceStage
    {
        public string Source { get; set; }
        public string Kind { get; set; }
        public int Visuals { get; set; }
        public int Built { get; set; }
        public int Formulas { get; set; }
        public List<TraceMigrationRow> Rows { get; set; } = new();
        public List<string> Notes { get; set; } = new();
    }

    public class TraceMigrationRow
    {
        public string Id { get; set; }
        public string Page { get; set; }
        public string SourceType { get; set; }
        public string SourceTitle { get; set; }
        public string Widget { get; set; }
        /// <summary>built | empty | failed | skipped</summary>
        public string Status { get; set; }
        public string Reason { get; set; }
        public List<ReferenceFieldMap> Fields { get; set; } = new();
    }
}
