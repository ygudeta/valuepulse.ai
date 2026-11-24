using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.Graph.Semantic;
using Dimension = ValuePulse.Backend.Models.API.BI.Dimension;
using Measure = ValuePulse.Backend.Models.API.BI.Measure;
using GraphDimension = ValuePulse.Backend.Models.Graph.Semantic.Dimension;
using GraphMeasure = ValuePulse.Backend.Models.Graph.Semantic.Measure;

namespace ValuePulse.Backend.API.Hubs
{
    public static class WidgetEnrichmentHelper
    {
        /// <summary>
        /// Enriches the Measures and Dimensions of a WidgetCommon using the deep metadata
        /// available in the OrchestrationContext's SemanticViews.
        /// </summary>
        public static void EnrichWidgetFields(WidgetCommon widget, ChartComponent component, OrchestrationContext context)
        {
            // 1. Initialize lists to prevent null references
            widget.Measures ??= new List<Measure>();
            widget.Dimensions ??= new List<Dimension>();

            var allViews = context.SemanticViews ?? new List<SemanticViewVertex>();

            // 2. Enrich and Add Used Metrics (from AI execution)
            if (component.UsedMetrics != null)
            {
                foreach (var metric in component.UsedMetrics)
                {
                    if (widget.Measures.Any(m => m.Id == metric.Id)) continue; // Deduplicate

                    var richMeasure = FindRichMeasure(allViews, metric.Id, metric.Name, metric.SqlAlias);
                    widget.Measures.Add(new Measure
                    {
                        Id = metric.Id,
                        Name = richMeasure?.Name ?? metric.Name,
                        Label = richMeasure?.Label ?? richMeasure?.Name ?? metric.Name,
                        Expression = richMeasure?.Expression ?? metric.Expression,
                        DataType = richMeasure?.DataType,
                        Flag = "measure",
                        Description = richMeasure?.Description ?? metric.Expression,
                        Synonym = richMeasure?.Synonyms ?? new List<string>()
                    });
                }
            }

            // 3. Enrich and Add Used Dimensions (from AI execution)
            if (component.UsedDimensions != null)
            {
                foreach (var dim in component.UsedDimensions)
                {
                    if (widget.Dimensions.Any(d => d.Id == dim.Id)) continue; // Deduplicate

                    var richDim = FindRichDimension(allViews, dim.Id, dim.Name, dim.SqlAlias);
                    widget.Dimensions.Add(new Dimension
                    {
                        Id = dim.Id,
                        Name = richDim?.Name ?? dim.Name,
                        Label = richDim?.Label ?? richDim?.Name ?? dim.Name,
                        Type = richDim?.DataType,
                        Flag = "dimension",
                        Description = richDim?.Description ?? dim.Expression,
                        Synonym = richDim?.Synonyms ?? new List<string>()
                    });
                }
            }

            // 4. Enrich Chart References (Visual mappings like Single/X/Y)
            if (component.ChartMetrics != null)
            {
                var allReferenced = new List<ValuePulse.Backend.Models.API.BI.SemanticView>();

                if (component.ChartMetrics.Single != null) allReferenced.AddRange(component.ChartMetrics.Single);
                if (component.ChartMetrics.X != null) allReferenced.AddRange(component.ChartMetrics.X);
                if (component.ChartMetrics.Y != null) allReferenced.AddRange(component.ChartMetrics.Y);

                foreach (var refField in allReferenced)
                {
                    if (refField.Flag == "measure" || refField.Flag == "numeric")
                    {
                        if (!widget.Measures.Any(m => m.Id == refField.Id))
                        {
                            var richMeasure = FindRichMeasure(allViews, refField.Id, refField.Name, null);
                            widget.Measures.Add(new Measure
                            {
                                Id = refField.Id,
                                Name = richMeasure?.Name ?? refField.Name,
                                Label = richMeasure?.Label ?? richMeasure?.Name ?? refField.Name,
                                Expression = richMeasure?.Expression ?? refField.Expression,
                                DataType = richMeasure?.DataType,
                                Flag = "measure",
                                Description = richMeasure?.Description,
                                Synonym = richMeasure?.Synonyms ?? new List<string>()
                            });
                        }
                    }
                    else // Assume dimension
                    {
                        if (!widget.Dimensions.Any(d => d.Id == refField.Id))
                        {
                            var richDim = FindRichDimension(allViews, refField.Id, refField.Name, null);
                            widget.Dimensions.Add(new Dimension
                            {
                                Id = refField.Id,
                                Name = richDim?.Name ?? refField.Name,
                                Label = richDim?.Label ?? richDim?.Name ?? refField.Name,
                                Type = richDim?.DataType,
                                Flag = "dimension",
                                Description = richDim?.Description,
                                Synonym = richDim?.Synonyms ?? new List<string>()
                            });
                        }
                    }
                }
            }
        }

        // --- INTERNAL LOOKUP HELPERS ---

        private static GraphMeasure FindRichMeasure(
            IEnumerable<SemanticViewVertex> views,
            string id,
            string name,
            string sqlAlias)
        {
            foreach (var view in views)
            {
                if (view.Measures == null) continue;

                var match = view.Measures.FirstOrDefault(m =>
                    string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(m.Name, id, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(sqlAlias) && string.Equals(m.Name, sqlAlias, StringComparison.OrdinalIgnoreCase)));

                if (match != null) return match;
            }
            return null;
        }

        private static GraphDimension FindRichDimension(
            IEnumerable<SemanticViewVertex> views,
            string id,
            string name,
            string sqlAlias)
        {
            foreach (var view in views)
            {
                if (view.Dimensions != null)
                {
                    var match = view.Dimensions.FirstOrDefault(d =>
                        string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(d.Name, id, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrEmpty(sqlAlias) && string.Equals(d.Name, sqlAlias, StringComparison.OrdinalIgnoreCase)));

                    if (match != null) return match;
                }

                if (view.TableColumns != null)
                {
                    var colMatch = view.TableColumns.FirstOrDefault(c =>
                        string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(c.Name, id, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrEmpty(sqlAlias) && string.Equals(c.Name, sqlAlias, StringComparison.OrdinalIgnoreCase)));

                    if (colMatch != null) return colMatch;
                }
            }
            return null;
        }
    }
}
