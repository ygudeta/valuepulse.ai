using System.Globalization;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Utility
{
    /// <summary>
    /// Business-user-facing names and notes for job runs and tasks.
    /// Technical detail (raw exceptions, full table paths) is kept out of names/notes; raw errors stay in task logs.
    /// </summary>
    public static class JobDescriptionGenerator
    {
        // ---------------------------------------------------------------- runs

        public static string GenerateRunName(JobExecution job)
        {
            return job.JobType switch
            {
                JobType.MetadataExtraction => "Catalog scan & AI enrichment",
                JobType.LineageExtraction => "Data lineage discovery",
                JobType.ProductDiscovery => "Product relationship discovery",
                JobType.GlossaryGeneration => "Business glossary generation",
                JobType.DashboardRefresh => "Dashboard refresh",
                JobType.QualityRuleGeneration => "Data quality checks",
                _ => "Data pipeline run"
            };
        }

        public static string GenerateRunNote(JobExecution job)
        {
            if (job.Status == JobStatus.Failed)
                return $"Stopped: {ExplainError(job.Error)}";

            return job.JobType switch
            {
                JobType.MetadataExtraction => "Reads the tables in your catalog, then uses AI to describe them, suggest KPIs and quality checks, and make them searchable.",
                JobType.LineageExtraction => "Traces where data comes from and where it flows next.",
                JobType.ProductDiscovery => "Finds how this product's data assets relate and builds its business ontology.",
                JobType.GlossaryGeneration => "Turns technical metadata into plain-language business terms.",
                JobType.DashboardRefresh => "Refreshes dashboard widgets with the latest data.",
                JobType.QualityRuleGeneration => "Profiles the data and suggests or checks quality rules.",
                _ => "Processing data."
            };
        }

        /// <summary>Run note that summarises progress across its tasks, e.g. "211 tables · 1,050 of 1,266 steps done · 3 need attention: …".</summary>
        public static string GenerateRunNote(JobExecution parent, IReadOnlyCollection<JobExecution> tasks)
        {
            var steps = tasks.Where(t => t.Id != parent.Id).ToList();
            if (steps.Count == 0)
                return GenerateRunNote(parent);

            var c = CultureInfo.InvariantCulture;
            var tables = steps.Select(t => ParseTablePath(t.JobName)).Where(p => p != null).Distinct().Count();
            var products = steps.Select(t => ParseProductName(t.JobName)).Where(p => p != null).Distinct().Count();
            var done = steps.Count(t => t.Status == JobStatus.Succeeded);
            var failed = steps.Where(t => t.Status == JobStatus.Failed).ToList();

            var parts = new List<string>();
            if (tables > 0) parts.Add(tables == 1 ? "1 table" : $"{tables.ToString("N0", c)} tables");
            else if (products > 0) parts.Add(products == 1 ? "1 product" : $"{products.ToString("N0", c)} products");
            parts.Add($"{done.ToString("N0", c)} of {steps.Count.ToString("N0", c)} steps done");

            if (failed.Count > 0)
            {
                // Report the most common cause in plain language.
                var topReason = failed
                    .GroupBy(t => ExplainError(t.Error))
                    .OrderByDescending(g => g.Count())
                    .First().Key;
                parts.Add($"{failed.Count.ToString("N0", c)} need attention: {topReason}");
            }

            return string.Join(" · ", parts);
        }

        // ---------------------------------------------------------------- tasks

        /// <summary>Order of steps within one table's pipeline, so a table's steps sit together in the list.</summary>
        public static int StepOrder(JobType type) => type switch
        {
            JobType.MetadataExtraction => 0,
            JobType.ProfilingSetup => 1,
            JobType.ColumnClassification => 2,
            JobType.TableSummaryGeneration => 3,
            JobType.SemanticAnalysis => 4,
            JobType.KpiGeneration => 5,
            JobType.QualityRuleGeneration => 6,
            JobType.Vectorization => 7,
            _ => 8
        };

        /// <summary>Business-friendly task name, e.g. "Suggest KPIs · Crew Flight".</summary>
        public static string GenerateTaskName(JobExecution task, string? targetName = null)
        {
            var step = StepLabel(task.JobType);
            var table = ParseTablePath(task.JobName);
            var target = table != null ? Humanize(table.Value.Table) : (string.IsNullOrWhiteSpace(targetName) ? null : targetName);

            if (table == null && ParseProductName(task.JobName) is string product)
                return $"{step} · {product}";

            if (task.JobType == JobType.MetadataExtraction)
            {
                var source = ParseConnectionName(task.JobName);
                return source != null ? $"{step} · {source}" : step;
            }

            return target != null ? $"{step} · {target}" : step;
        }

        /// <summary>What the step does for the business, plus where the table lives; on failure, the plain-language reason.</summary>
        public static string GenerateTaskNote(JobExecution task)
        {
            if (task.Status == JobStatus.Failed)
                return ExplainError(task.Error);

            var what = StepDescription(task.JobType);
            var table = ParseTablePath(task.JobName);
            return table != null ? $"{what} ({table.Value.Location})" : what;
        }

        /// <summary>Stable step key for the UI grid.</summary>
        public static string StepKey(JobType type) => type switch
        {
            JobType.MetadataExtraction => "catalog",
            JobType.ProfilingSetup => "profile",
            JobType.ColumnClassification => "columns",
            JobType.TableSummaryGeneration => "describe",
            JobType.SemanticAnalysis => "meaning",
            JobType.KpiGeneration => "kpis",
            JobType.QualityRuleGeneration => "quality",
            JobType.Vectorization => "search",
            JobType.LineageExtraction => "lineage",
            JobType.RelationshipDiscovery => "relationships",
            JobType.OntologyGeneration => "ontology",
            JobType.GlossaryGeneration => "glossary",
            JobType.WidgetRefresh => "widget",
            _ => "other"
        };

        public static ValuePulse.Backend.Models.API.Jobs.TaskStep Step(JobType type) =>
            new() { Key = StepKey(type), Label = StepLabel(type), Short = StepShort(type), Order = StepOrder(type) };

        private static string StepShort(JobType type) => type switch
        {
            JobType.MetadataExtraction => "Catalog",
            JobType.ProfilingSetup => "Profile",
            JobType.ColumnClassification => "Columns",
            JobType.TableSummaryGeneration => "Describe",
            JobType.SemanticAnalysis => "Meaning",
            JobType.KpiGeneration => "KPIs",
            JobType.QualityRuleGeneration => "Quality",
            JobType.Vectorization => "Search",
            JobType.LineageExtraction => "Lineage",
            JobType.RelationshipDiscovery => "Relations",
            JobType.OntologyGeneration => "Ontology",
            JobType.GlossaryGeneration => "Glossary",
            JobType.WidgetRefresh => "Widget",
            _ => "Other"
        };

        /// <summary>Catalog / schema / table of a table-level task, parsed from its job name; null for run-level tasks.</summary>
        public static ValuePulse.Backend.Models.API.Jobs.TaskTarget? Target(JobExecution task)
        {
            if (string.IsNullOrWhiteSpace(task.JobName)) return null;
            var m = TablePathRx.Match(task.JobName);
            if (!m.Success) return null;
            var seg = m.Groups["path"].Value.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (seg.Length == 0) return null;
            return new ValuePulse.Backend.Models.API.Jobs.TaskTarget
            {
                Catalog = seg.Length >= 3 ? seg[^3] : null,
                Schema = seg.Length >= 2 ? seg[^2] : null,
                Table = seg[^1],
                Label = Humanize(seg[^1]),
            };
        }

        private static string StepLabel(JobType type) => type switch
        {
            JobType.MetadataExtraction => "Read catalog",
            JobType.ColumnClassification => "Understand columns",
            JobType.TableSummaryGeneration => "Describe table",
            JobType.SemanticAnalysis => "Map business meaning",
            JobType.KpiGeneration => "Suggest KPIs",
            JobType.ProfilingSetup => "Prepare data profiling",
            JobType.QualityRuleGeneration => "Suggest quality checks",
            JobType.Vectorization => "Make searchable",
            JobType.LineageExtraction => "Trace data lineage",
            JobType.RelationshipDiscovery => "Find related tables",
            JobType.OntologyGeneration => "Build business ontology",
            JobType.GlossaryGeneration => "Write business glossary",
            JobType.WidgetRefresh => "Refresh widget",
            _ => "Process data"
        };

        private static string StepDescription(JobType type) => type switch
        {
            JobType.MetadataExtraction => "Lists the tables and columns available in the data source.",
            JobType.ColumnClassification => "Identifies what each column holds, such as dates, amounts or personal data.",
            JobType.TableSummaryGeneration => "Writes a plain-language description of what this table contains.",
            JobType.SemanticAnalysis => "Links columns to business terms so people can ask questions in plain language.",
            JobType.KpiGeneration => "Proposes business metrics this table can measure.",
            JobType.ProfilingSetup => "Sets up statistics on values, ranges and completeness.",
            JobType.QualityRuleGeneration => "Proposes checks that catch missing, invalid or unusual values.",
            JobType.Vectorization => "Adds this table to search so people can find it by meaning.",
            JobType.LineageExtraction => "Traces where data comes from and where it goes.",
            JobType.RelationshipDiscovery => "Finds tables that can be joined together.",
            JobType.OntologyGeneration => "Maps business concepts and how they relate.",
            JobType.GlossaryGeneration => "Turns technical metadata into business terms.",
            JobType.WidgetRefresh => "Updates this widget with the latest data.",
            _ => "Processing."
        };

        // ---------------------------------------------------------------- errors

        /// <summary>
        /// Translates a raw exception into a short, actionable sentence for business users.
        /// The raw text is still returned to the UI in task logs for administrators.
        /// </summary>
        public static string ExplainError(string? error)
        {
            if (string.IsNullOrWhiteSpace(error))
                return "Something went wrong during this step. An administrator can see the technical details.";

            bool Has(params string[] needles) => needles.Any(n => error.Contains(n, StringComparison.OrdinalIgnoreCase));

            if (Has("credential 'api-key' is missing", "API key is not configured", "ANTHROPIC_API_KEY"))
                return "The AI service isn't set up yet. An administrator needs to add the AI provider key.";
            if (Has("credit balance is too low"))
                return "The AI service account is out of credit. An administrator needs to add credit.";
            if (Has("rate_limit", "rate limit", "429", "overloaded", "529"))
                return "The AI service was busy. Run the job again in a few minutes.";
            if (Has("declined this request", "refusal"))
                return "The AI declined to process this content.";
            if (Has("Invalid access token", "PERMISSION_DENIED", "401", "403", "Unauthorized", "Forbidden"))
                return "Couldn't sign in to the data source or service. Check the connection's credentials.";
            // Unreachable services are checked before timeouts: SDK retries against a missing host often end in a
            // cancellation, which used to be reported as "took too long". Both now carry the real error text.
            if (Has("No such host", "Connection refused", "SocketException", "HttpRequestException", "Name or service not known", "nodename nor servname"))
                return $"Couldn't reach a required service: {RawDetail(error)}";
            if (Has("TaskCanceledException", "timed out", "timeout"))
                return $"This step was stopped before it finished: {RawDetail(error)}";
            if (Has("JsonException", "deserializ", "is an invalid start of a value"))
                return "The AI's answer couldn't be read. Running the job again usually fixes this.";
            if (Has("warehouse", "WAREHOUSE") && Has("stopped", "not running", "does not exist"))
                return "The Databricks SQL warehouse isn't available. Check that it's running and the ID is correct.";

            return $"Something went wrong during this step: {RawDetail(error)}";
        }

        /// <summary>Prefix of the Error stored on a search-index step that finished with a warning.</summary>
        public const string SearchIndexSkippedPrefix = "Search indexing skipped: ";

        /// <summary>A step that finished but recorded a problem (Succeeded with an Error), e.g. search indexing skipped.</summary>
        public static bool IsWarning(JobExecution job) =>
            job.Status == JobStatus.Succeeded && !string.IsNullOrWhiteSpace(job.Error);

        /// <summary>First line of an error (inner-most message for exceptions), trimmed for display.</summary>
        public static string RawDetail(Exception ex)
        {
            var e = ex;
            while (e.InnerException != null) e = e.InnerException;
            return RawDetail(e == ex ? ex.Message : $"{ex.Message} ({e.Message})");
        }

        public static string RawDetail(string? error)
        {
            var line = (error ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
            return line.Length > 300 ? line[..300] + "…" : line;
        }

        // ---------------------------------------------------------------- helpers

        private static readonly Regex TablePathRx = new(@" for table (?<path>[^\s]+)\s*$", RegexOptions.Compiled);
        private static readonly Regex ProductRx = new(@" for product (?<name>.+)$", RegexOptions.Compiled);
        private static readonly Regex ConnectionRx = new(@" for Connection (?<name>.+)$", RegexOptions.Compiled);

        /// <summary>Parses "… for table catalog.schema.table" into its parts.</summary>
        private static (string Table, string Location)? ParseTablePath(string? jobName)
        {
            if (string.IsNullOrWhiteSpace(jobName)) return null;
            var m = TablePathRx.Match(jobName);
            if (!m.Success) return null;

            var segments = m.Groups["path"].Value.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0) return null;
            var table = segments[^1];
            var location = segments.Length > 1 ? string.Join(" › ", segments[..^1]) + " › " + table : table;
            return (table, location);
        }

        private static string? ParseProductName(string? jobName)
        {
            if (string.IsNullOrWhiteSpace(jobName)) return null;
            var m = ProductRx.Match(jobName);
            return m.Success ? m.Groups["name"].Value.Trim() : null;
        }

        private static string? ParseConnectionName(string? jobName)
        {
            if (string.IsNullOrWhiteSpace(jobName)) return null;
            var m = ConnectionRx.Match(jobName);
            return m.Success ? m.Groups["name"].Value.Trim() : null;
        }

        /// <summary>"crew_schedule_flight" → "Crew Schedule Flight".</summary>
        private static string Humanize(string identifier)
        {
            var words = Regex.Replace(identifier, "([a-z0-9])([A-Z])", "$1 $2")
                .Replace('_', ' ').Replace('-', ' ')
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Length <= 3 && w.All(char.IsUpper) ? w : char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant());
            return string.Join(' ', words);
        }

        public static string MapToTaskType(JobType type)
        {
            return type switch
            {
                JobType.MetadataExtraction => "initial",
                JobType.ColumnClassification => "column",
                JobType.KpiGeneration => "kpi",
                JobType.ProfilingSetup => "profile",
                JobType.TableSummaryGeneration => "table",
                JobType.RelationshipDiscovery => "table",
                JobType.OntologyGeneration => "semantic",
                JobType.GlossaryGeneration => "semantic",
                JobType.WidgetRefresh => "widget",
                _ => "table"
            };
        }

        public static string MapStatus(JobStatus status) => status.ToString().ToLower();
    }
}
