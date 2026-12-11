using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Repository.DataQuality;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Services.DataQuality;

namespace ValuePulse.Backend.Services
{
    /// <summary>
    /// Builds <see cref="Insights"/> for GET /products/{id}/insights (workflow KPIs, DQ metrics, ECharts options).
    /// </summary>
    public static class ProductInsightsBuilder
    {
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        /// <summary>One recorded access to the product (from the Audit log): when, and the permission used.</summary>
        public readonly record struct UsageEvent(DateTime AtUtc, string Action);

        /// <summary>Permissions that mean someone queried or asked about the data (the rest are views).</summary>
        private static bool IsQuery(string action) =>
            action is "productQuery" or "productAIChat";

        /// <param name="repositoryTableKey">Table repository id (without Table/ prefix), or null to skip DQ metrics.</param>
        /// <param name="usage">Allowed accesses to the product in the last 12 months (Audit log; repeats within 5 min are collapsed).</param>
        /// <remarks>
        /// Only real records are shown. Where nothing has been recorded yet the value says so ("No data yet")
        /// instead of a made-up number (this used to fill gaps with random values).
        /// </remarks>
        public static async Task<Insights> BuildAsync(
            ProductDB product,
            IReadOnlyList<WorkflowDB> workflows,
            RepositoryQualityLoader qualityLoader,
            string? repositoryTableKey,
            IReadOnlyList<UsageEvent>? usage = null)
        {
            usage ??= Array.Empty<UsageEvent>();

            RepositoryQuality? quality = null;
            if (!string.IsNullOrEmpty(repositoryTableKey))
            {
                quality = await qualityLoader.LoadRepositoryQualityAsync("Table/" + repositoryTableKey).ConfigureAwait(false);
            }

            var monthBuckets = BuildLast12MonthBuckets(DateTime.UtcNow);
            var demandByMonth = new int[12];
            foreach (var w in workflows)
            {
                var m = w.CreatedDate.ToUniversalTime();
                var idx = monthBuckets.FindIndex(b => b.Year == m.Year && b.Month == m.Month);
                if (idx >= 0) demandByMonth[idx]++;
            }

            // Usage: views and queries recorded in the Audit log, per month.
            var usageByMonth = new int[12];
            foreach (var u in usage)
            {
                var at = u.AtUtc;
                var idx = monthBuckets.FindIndex(b => b.Year == at.Year && b.Month == at.Month);
                if (idx >= 0) usageByMonth[idx]++;
            }

            var monthLabels = monthBuckets.Select(b => b.ToString("MMM", CultureInfo.InvariantCulture)).ToList();

            var comboId = Guid.NewGuid().ToString();
            var pieId = Guid.NewGuid().ToString();

            var statusGroups = workflows
                .GroupBy(w => NormalizeStatus(w.Status))
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            var totalForPie = workflows.Count;
            var pieData = BuildPieSeriesData(statusGroups);

            return new Insights
            {
                Sla = product.Sla > 0 ? product.Sla : 0,
                Kpis = BuildKpis(workflows),
                Metrics = BuildMetrics(quality, usage),
                Charts = new List<Chart>
                {
                    new Chart
                    {
                        Id = comboId,
                        Type = "bar",
                        Name = "Demand & Usage History",
                        Option = SerializeOption(BuildDemandUsageOption(monthLabels, demandByMonth, usageByMonth))
                    },
                    new Chart
                    {
                        Id = pieId,
                        Type = "pie",
                        Name = "Request-Approval Workflows",
                        Option = SerializeOption(BuildPieOption(totalForPie, pieData))
                    }
                }
            };
        }

        /// <summary>Last 12 calendar months ending at <paramref name="utcNow"/> (month start alignment).</summary>
        private static List<DateTime> BuildLast12MonthBuckets(DateTime utcNow)
        {
            var list = new List<DateTime>(12);
            var d = new DateTime(utcNow.Year, utcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            for (var i = 11; i >= 0; i--)
            {
                list.Add(d.AddMonths(-i));
            }

            return list;
        }

        private static string NormalizeStatus(string? status)
        {
            if (string.IsNullOrWhiteSpace(status)) return "unknown";
            return status.Trim().ToLowerInvariant();
        }

        private static List<Kpi> BuildKpis(IReadOnlyList<WorkflowDB> workflows)
        {
            var total = workflows.Count;
            int Count(string s) => workflows.Count(w => string.Equals(w.Status, s, StringComparison.OrdinalIgnoreCase));

            var kpis = new List<Kpi>
            {
                new Kpi { Label = "Requested", Value = total },
                new Kpi { Label = "Approved", Value = Count("approved") },
                new Kpi { Label = "Pending", Value = Count("pending") },
                new Kpi { Label = "Rejected", Value = Count("rejected") }
            };

            double revenue = 0;
            foreach (var w in workflows)
            {
                if (w.Roi?.Money != null)
                    revenue += w.Roi.Money.Value;
            }

            kpis.Add(new Kpi
            {
                Label = "Revenue",
                Value = FormatMoneyShort(revenue)
            });

            double savingsEstimate = 0;
            foreach (var w in workflows)
            {
                if (w.Saving?.Time != null)
                    savingsEstimate += w.Saving.Time.Value * Math.Max(1, w.Saving.People);
            }

            kpis.Add(new Kpi
            {
                Label = "Savings",
                Value = savingsEstimate > 0 ? FormatMoneyShort(savingsEstimate) : "$0"
            });

            return kpis;
        }

        private static string FormatMoneyShort(double amount)
        {
            if (amount <= 0) return "$0";
            if (amount >= 1_000_000) return $"${amount / 1_000_000:0.#}M";
            if (amount >= 1_000) return $"${amount / 1_000:0.#}K";
            return $"${amount:0.#}";
        }

        private const string NoDataYet = "No data yet";

        private static List<Metric> BuildMetrics(RepositoryQuality? quality, IReadOnlyList<UsageEvent> usage)
        {
            var list = new List<Metric>();

            if (quality?.Rows != null && quality.Rows.Count > 0)
            {
                var last = quality.Rows.OrderByDescending(r => r.Date).First();
                var ago = DateTime.UtcNow - last.Date.ToUniversalTime();
                var hours = Math.Max(0, (int)ago.TotalHours);
                list.Add(new Metric { Label = "Data Freshness", Value = hours == 0 ? "just now" : $"{hours} hours ago" });
            }
            else
            {
                list.Add(new Metric { Label = "Data Freshness", Value = "Not checked yet" });
            }

            // Real activity from the Audit log instead of an invented "popularity score".
            var since = DateTime.UtcNow.AddDays(-30);
            var recent = usage.Where(u => u.AtUtc >= since).ToList();
            var queries = recent.Count(u => IsQuery(u.Action));
            var views = recent.Count - queries;
            list.Add(new Metric { Label = "Views (last 30 days)", Value = views > 0 ? views.ToString("N0", CultureInfo.InvariantCulture) : "None yet" });
            list.Add(new Metric { Label = "Queries (last 30 days)", Value = queries > 0 ? queries.ToString("N0", CultureInfo.InvariantCulture) : "None yet" });

            if (quality?.Rules != null && quality.Rules.Count > 0)
            {
                long p = 0, f = 0, w = 0;
                foreach (var rule in quality.Rules)
                {
                    p += rule.Result?.Passed ?? 0;
                    f += rule.Result?.Failed ?? 0;
                    w += rule.Result?.Warning ?? 0;
                }

                var denom = p + f + w;
                var pct = denom > 0 ? 100.0 * p / denom : 0;
                list.Add(new Metric { Label = "Data Accuracy", Value = $"{pct:F1}%" });
            }
            else
            {
                list.Add(new Metric { Label = "Data Accuracy", Value = "No quality checks run yet" });
            }

            if (quality?.Integrity?.Stability != null && quality.Integrity.Stability.Count > 0)
            {
                var st = quality.Integrity.Stability[^1];
                var errorRate = (100.0 - st) / 100.0;
                list.Add(new Metric { Label = "Stability (Error Rate)", Value = $"{errorRate:0.##}" });
            }
            else
            {
                list.Add(new Metric { Label = "Stability (Error Rate)", Value = NoDataYet });
            }

            return list;
        }

        private static List<object> BuildPieSeriesData(Dictionary<string, int> statusGroups)
        {
            string LabelFor(string key) => key switch
            {
                "pending" => "Pending",
                "approved" => "Approved",
                "rejected" => "Rejected",
                "expired" => "Expired",
                "escalated" => "Tracked",
                _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key)
            };

            var order = new[] { "pending", "approved", "escalated", "rejected", "expired" };
            var result = new List<object>();
            foreach (var k in order)
            {
                if (statusGroups.TryGetValue(k, out var c) && c > 0)
                    result.Add(new Dictionary<string, object> { ["value"] = c, ["name"] = LabelFor(k) });
            }

            foreach (var kv in statusGroups)
            {
                if (order.Contains(kv.Key)) continue;
                if (kv.Value > 0)
                    result.Add(new Dictionary<string, object> { ["value"] = kv.Value, ["name"] = LabelFor(kv.Key) });
            }

            // No requests: leave the ring empty (the centre says so) rather than drawing a full fake slice.
            return result;
        }

        private static object BuildDemandUsageOption(List<string> monthLabels, int[] demand, int[] usage)
        {
            var empty = demand.All(v => v == 0) && usage.All(v => v == 0);
            return new
            {
                backgroundColor = "transparent",
                // honest empty state when nothing has been recorded yet
                title = empty ? new { text = "No requests or usage recorded yet", left = "center", top = "middle", textStyle = new { fontSize = 13, fontWeight = "normal", color = "#888" } } : null,
                tooltip = new { trigger = "axis" },
                legend = new { bottom = 0, data = new[] { "Demand", "Usage" } },
                xAxis = new
                {
                    type = "category",
                    axisLine = new { show = false },
                    data = monthLabels
                },
                yAxis = new { type = "value", show = false },
                grid = new { left = 10, right = 10, top = 0, bottom = 60, containLabel = false },
                series = new object[]
                {
                    new
                    {
                        name = "Demand",
                        type = "bar",
                        itemStyle = new { borderRadius = new[] { 12, 12, 12, 12 } },
                        barWidth = "40%",
                        data = demand
                    },
                    new
                    {
                        name = "Usage",
                        type = "line",
                        data = usage,
                        smooth = true,
                        areaStyle = new { opacity = 0.2 },
                        lineStyle = new { width = 3 },
                        symbol = "circle",
                        symbolSize = 6
                    }
                }
            };
        }

        private static object BuildPieOption(int total, List<object> pieData)
        {
            return new
            {
                backgroundColor = "transparent",
                grid = new { left = 100, right = 0, top = 0 },
                title = new
                {
                    text = total.ToString(CultureInfo.InvariantCulture),
                    subtext = total == 0 ? "No requests yet" : null,
                    left = "center",
                    top = "center",
                    textVerticalAlign = "middle"
                },
                tooltip = new { trigger = "item" },
                legend = new { bottom = 0, itemWidth = 10, itemHeight = 10 },
                series = new object[]
                {
                    new
                    {
                        type = "pie",
                        center = new[] { "50%", "45%" },
                        radius = new[] { "50%", "75%" },
                        padAngle = 2,
                        itemStyle = new { borderRadius = 4 },
                        data = pieData
                    }
                }
            };
        }

        private static JsonElement SerializeOption(object graph)
        {
            return JsonSerializer.SerializeToElement(graph, JsonOpts);
        }
    }
}
