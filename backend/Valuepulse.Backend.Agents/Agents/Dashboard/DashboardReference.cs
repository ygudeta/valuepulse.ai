using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Valuepulse.Backend.Agents.Agents.Dashboard;

// =====================================================================================================================
// A dashboard to rebuild: a Power BI report (.pbix / .pbit / PBIR folder zip), a Tableau workbook (.twb / .twbx), or a
// picture of one (screenshot, PDF). Each is read into the same shape — pages of visuals with their type, title,
// fields and position, plus formulas, filters and colours — and the planner rebuilds it on the person's own data.
// =====================================================================================================================

public sealed class DashboardReference
{
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    [JsonPropertyName("fileName")] public string FileName { get; set; } = "";
    /// <summary>powerbi | tableau | image | pdf</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("pages")] public List<ReferencePage> Pages { get; set; } = new();
    [JsonPropertyName("measures")] public List<ReferenceMeasure> Measures { get; set; } = new();
    [JsonPropertyName("filters")] public List<string> Filters { get; set; } = new();
    [JsonPropertyName("fields")] public List<string> Fields { get; set; } = new();
    [JsonPropertyName("colors")] public List<string> Colors { get; set; } = new();
    [JsonPropertyName("notes")] public List<string> Notes { get; set; } = new();
    [JsonIgnore] public long CompanyId { get; set; }
    [JsonIgnore] public long UserId { get; set; }
    [JsonIgnore] public DateTime ReadAt { get; set; } = DateTime.UtcNow;

    [JsonIgnore] public IEnumerable<ReferenceVisual> DataVisuals => Pages.SelectMany(p => p.Visuals).Where(v => v.IsData);
}

public sealed class ReferencePage
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("width")] public double Width { get; set; }
    [JsonPropertyName("height")] public double Height { get; set; }
    [JsonPropertyName("visuals")] public List<ReferenceVisual> Visuals { get; set; } = new();
}

public sealed class ReferenceVisual
{
    /// <summary>"r1p2v3": unique across every reference of a request (the planner echoes it back)</summary>
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    /// <summary>kpi, line, area, column, bar, stacked, combo, pie, donut, table, matrix, map, scatter, heatmap, treemap, gauge, funnel, waterfall, slicer, text, image</summary>
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("sourceType")] public string? SourceType { get; set; }
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("measures")] public List<string> Measures { get; set; } = new();
    [JsonPropertyName("dimensions")] public List<string> Dimensions { get; set; } = new();
    /// <summary>position as fractions of the page (0..1)</summary>
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("y")] public double Y { get; set; }
    [JsonPropertyName("w")] public double W { get; set; }
    [JsonPropertyName("h")] public double H { get; set; }
    [JsonPropertyName("notes")] public string? Notes { get; set; }
    [JsonIgnore] public string Page { get; set; } = "";
    /// <summary>Migration: the widget title that rebuilds it, how its fields were mapped, or why it wasn't rebuilt.</summary>
    [JsonIgnore] public string? BuiltAs { get; set; }
    [JsonIgnore] public List<ReferenceFieldMap>? FieldMap { get; set; }
    [JsonIgnore] public string? SkipReason { get; set; }
    [JsonIgnore] public bool IsData => Type is not ("slicer" or "text" or "image" or "shape" or "button" or "");
}

public sealed class ReferenceMeasure
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("expression")] public string Expression { get; set; } = "";
    /// <summary>dax | tableau</summary>
    [JsonPropertyName("language")] public string Language { get; set; } = "";
}

public static class DashboardReferences
{
    private static readonly ConcurrentDictionary<string, DashboardReference> Store = new();
    public const long MaxBytes = 60L * 1024 * 1024;

    public static void Keep(DashboardReference r)
    {
        foreach (var old in Store.Where(kv => kv.Value.ReadAt < DateTime.UtcNow.AddHours(-6)).Select(kv => kv.Key).ToList()) Store.TryRemove(old, out _);
        Store[r.Id] = r;
    }

    /// <summary>The person's own references, by id (others' ids are ignored).</summary>
    public static List<DashboardReference> Get(IEnumerable<string>? ids, long companyId, long userId) =>
        (ids ?? Enumerable.Empty<string>()).Distinct().Select(id => Store.TryGetValue(id, out var r) ? r : null)
            .Where(r => r != null && r.CompanyId == companyId && r.UserId == userId).Cast<DashboardReference>().ToList();

    public static string KindOf(string fileName, string? contentType)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".pbix" or ".pbit" => "powerbi",
            ".twb" or ".twbx" => "tableau",
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" => "image",
            ".pdf" => "pdf",
            ".zip" => "zip",
            ".json" => "powerbi",
            _ => contentType?.StartsWith("image/") == true ? "image" : contentType == "application/pdf" ? "pdf" : "",
        };
    }

    public static string MediaType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".pdf" => "application/pdf",
        _ => "image/png",
    };

    /// <summary>Numbers every visual "r1p1v1"… so the planner can say which one each widget rebuilds.</summary>
    public static void Number(List<DashboardReference> refs)
    {
        for (var r = 0; r < refs.Count; r++)
            for (var p = 0; p < refs[r].Pages.Count; p++)
            {
                var page = refs[r].Pages[p];
                var v = 0;
                foreach (var vis in page.Visuals.OrderBy(x => Math.Round(x.Y, 2)).ThenBy(x => x.X))
                {
                    vis.Id = $"r{r + 1}p{p + 1}v{++v}";
                    vis.Page = page.Name;
                }
            }
    }

    // ---- what the planner reads ----

    public static string PlannerBlock(List<DashboardReference> refs)
    {
        if (refs.Count == 0) return "";
        var sb = new StringBuilder();
        sb.AppendLine("# REFERENCE DASHBOARD TO REBUILD (MIGRATION — THIS OVERRIDES THE COUNT AND LAYOUT RULES)");
        sb.AppendLine("The person attached an existing dashboard. Rebuild it on THIS data, as a faithful migration:");
        sb.AppendLine("- One widget per data visual below, in the same order, on a page with the same name (set `page` on every widget). Keep each visual's title; if it has none, write a short business title.");
        sb.AppendLine("- Set `referenceId` on each widget to the visual's id in [brackets]. Never invent ids, never reuse one.");
        sb.AppendLine("- Keep the visual's type: kpi/card -> Scalar; line/area -> Trend; column/bar -> Ranking (or Trend when the axis is a date); stacked/100% -> Composition; pie/donut -> Composition; table/matrix -> Table; map -> PointMap or Choropleth; scatter -> Correlation; heatmap -> Heatmap; treemap -> Composition; gauge -> Scalar; funnel -> Funnel.");
        sb.AppendLine("- Map each source field to the closest field in the schema by meaning (e.g. \"Sales\" -> revenue, \"Order Date\" -> booking date). Translate DAX / Tableau formulas to SQL over this schema, keeping the business meaning.");
        sb.AppendLine("- Fill `fieldMap` on each widget: [{\"from\": \"<source field>\", \"to\": \"<schema field or expression>\", \"note\": \"exact | closest | approximation: why\"}].");
        sb.AppendLine("- If a visual cannot be rebuilt at all (no comparable data), still list it in `notes` as \"Not rebuilt [id]: why\" — don't silently drop it.");
        sb.AppendLine("- Slicers and filters become `globalFilterCandidates` on the matching physical columns. Text boxes, images and buttons are skipped.");
        sb.AppendLine("- Do not add widgets the reference doesn't have, unless the request asks for more.");
        foreach (var r in refs)
        {
            sb.AppendLine();
            sb.AppendLine($"## {(r.Kind == "powerbi" ? "Power BI report" : r.Kind == "tableau" ? "Tableau workbook" : "Dashboard picture")}: {r.Title ?? r.FileName}");
            foreach (var p in r.Pages)
            {
                var visuals = p.Visuals.Where(v => v.IsData || v.Type == "slicer").ToList();
                if (visuals.Count == 0) continue;
                sb.AppendLine($"Page \"{p.Name}\":");
                foreach (var v in visuals.OrderBy(x => Math.Round(x.Y, 2)).ThenBy(x => x.X))
                {
                    var fields = new List<string>();
                    if (v.Measures.Count > 0) fields.Add("measures: " + string.Join(", ", v.Measures));
                    if (v.Dimensions.Count > 0) fields.Add("by: " + string.Join(", ", v.Dimensions));
                    sb.AppendLine($"  [{v.Id}] {v.Type}{(v.SourceType != null && v.SourceType != v.Type ? $" ({v.SourceType})" : "")} \"{v.Title ?? "untitled"}\" — {(fields.Count > 0 ? string.Join("; ", fields) : "fields not readable")}" +
                                  $"{(string.IsNullOrWhiteSpace(v.Notes) ? "" : $" — {v.Notes}")} @ x{v.X:0.00} y{v.Y:0.00} w{v.W:0.00} h{v.H:0.00}");
                }
            }
            if (r.Measures.Count > 0)
            {
                sb.AppendLine("Formulas in the source:");
                foreach (var m in r.Measures.Take(40)) sb.AppendLine($"  {m.Name} = {Clip(m.Expression, 300)} ({m.Language})");
            }
            if (r.Filters.Count > 0) sb.AppendLine("Filters / slicers: " + string.Join(", ", r.Filters.Distinct().Take(15)));
            if (r.Notes.Count > 0) sb.AppendLine("About the source: " + string.Join(" ", r.Notes.Take(5)));
        }
        return sb.ToString();
    }

    /// <summary>Words that help find the right tables (titles, field names) for grounding.</summary>
    public static string GroundingWords(List<DashboardReference> refs) =>
        string.Join(", ", refs.SelectMany(r => r.Pages.SelectMany(p => p.Visuals.SelectMany(v => v.Measures.Concat(v.Dimensions).Append(v.Title ?? ""))).Concat(r.Fields))
            .Select(Readable).Where(x => x.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase).Take(80));

    public static string Readable(string field)
    {
        var f = field.Trim();
        // "Sum(Sales.Amount)" -> "Sum of Amount", "Sales.Amount" -> "Amount"
        var agg = Regex.Match(f, @"^(\w+)\((?:[^.()]+\.)?([^()]+)\)$");
        if (agg.Success) return $"{agg.Groups[1].Value} of {agg.Groups[2].Value}";
        var dot = f.IndexOf('.');
        return dot > 0 && dot < f.Length - 1 && !f.Contains('(') ? f[(dot + 1)..] : f;
    }

    private static string Clip(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    // =================================================================================================================
    // Power BI
    // =================================================================================================================

    public static DashboardReference ReadPowerBi(string fileName, Stream content)
    {
        var r = new DashboardReference { FileName = fileName, Kind = "powerbi", Title = Path.GetFileNameWithoutExtension(fileName) };
        using var zip = new ZipArchive(content, ZipArchiveMode.Read);
        var layout = zip.Entries.FirstOrDefault(e => e.FullName.Equals("Report/Layout", StringComparison.OrdinalIgnoreCase));
        if (layout != null) ReadLegacyLayout(r, Text(layout));
        // PBIR (Power BI Project): definition/pages/<id>/page.json + visuals/<id>/visual.json
        var pageJsons = zip.Entries.Where(e => Regex.IsMatch(e.FullName, @"(^|/)pages/[^/]+/page\.json$", RegexOptions.IgnoreCase)).ToList();
        if (layout == null && pageJsons.Count > 0) ReadPbir(r, zip, pageJsons);
        // measures: a template's DataModelSchema (JSON) or a project's TMDL files
        var schema = zip.Entries.FirstOrDefault(e => e.FullName.Equals("DataModelSchema", StringComparison.OrdinalIgnoreCase));
        if (schema != null) ReadModelSchema(r, Text(schema));
        foreach (var t in zip.Entries.Where(e => e.FullName.EndsWith(".tmdl", StringComparison.OrdinalIgnoreCase)))
            ReadTmdl(r, Text(t));
        if (layout == null && pageJsons.Count == 0)
            throw new InvalidDataException("This doesn't look like a Power BI report: no report layout inside. Save it as .pbix/.pbit, or zip the PBIP folder.");
        if (r.Measures.Count == 0 && fileName.EndsWith(".pbix", StringComparison.OrdinalIgnoreCase))
            r.Notes.Add("Measure formulas (DAX) are compressed inside a .pbix; measures are rebuilt from their names. Export a .pbit (File > Export > Power BI template) to carry the DAX over.");
        return r;
    }

    /// <summary>Power BI stores these as UTF-16 (sometimes UTF-8).</summary>
    private static string Text(ZipArchiveEntry e)
    {
        using var s = e.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        var b = ms.ToArray();
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 2 && b[1] == 0 && b[0] != 0) return Encoding.Unicode.GetString(b);
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
        return Encoding.UTF8.GetString(b);
    }

    private static readonly Dictionary<string, string> PbiTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["card"] = "kpi", ["cardVisual"] = "kpi", ["multiRowCard"] = "kpi", ["kpi"] = "kpi", ["gauge"] = "gauge",
        ["lineChart"] = "line", ["areaChart"] = "area", ["stackedAreaChart"] = "area",
        ["lineClusteredColumnComboChart"] = "combo", ["lineStackedColumnComboChart"] = "combo",
        ["clusteredColumnChart"] = "column", ["columnChart"] = "column", ["stackedColumnChart"] = "stacked", ["hundredPercentStackedColumnChart"] = "stacked",
        ["clusteredBarChart"] = "bar", ["barChart"] = "bar", ["stackedBarChart"] = "stacked", ["hundredPercentStackedBarChart"] = "stacked",
        ["ribbonChart"] = "stacked", ["waterfallChart"] = "waterfall", ["funnel"] = "funnel",
        ["pieChart"] = "pie", ["donutChart"] = "donut", ["treemap"] = "treemap",
        ["tableEx"] = "table", ["table"] = "table", ["pivotTable"] = "matrix", ["matrix"] = "matrix",
        ["map"] = "map", ["filledMap"] = "map", ["azureMap"] = "map", ["shapeMap"] = "map",
        ["scatterChart"] = "scatter", ["decompositionTree"] = "treemap",
        ["slicer"] = "slicer", ["advancedSlicerVisual"] = "slicer", ["listSlicer"] = "slicer",
        ["textbox"] = "text", ["image"] = "image", ["shape"] = "shape", ["basicShape"] = "shape", ["actionButton"] = "button",
    };
    private static readonly HashSet<string> MeasureRoles = new(StringComparer.OrdinalIgnoreCase) { "Y", "Y2", "Values", "Size", "Value", "Tooltips", "Target", "Gradient", "X" };

    private static void ReadLegacyLayout(DashboardReference r, string json)
    {
        var root = JsonNode.Parse(json);
        foreach (var section in root?["sections"]?.AsArray() ?? new JsonArray())
        {
            var page = new ReferencePage
            {
                Name = section?["displayName"]?.ToString() ?? "Page",
                Width = Num(section?["width"]) ?? 1280,
                Height = Num(section?["height"]) ?? 720,
            };
            foreach (var f in Filters(section?["filters"]?.ToString())) r.Filters.Add(f);
            foreach (var vc in section?["visualContainers"]?.AsArray() ?? new JsonArray())
            {
                JsonNode? config = null;
                try { config = JsonNode.Parse(vc?["config"]?.ToString() ?? "{}"); } catch { /* unreadable visual */ }
                var single = config?["singleVisual"];
                if (single == null) continue; // groups
                var v = PbiVisual(single, Num(vc?["x"]) ?? 0, Num(vc?["y"]) ?? 0, Num(vc?["width"]) ?? 0, Num(vc?["height"]) ?? 0, page);
                page.Visuals.Add(v);
                foreach (var f in Filters(vc?["filters"]?.ToString())) r.Filters.Add(f);
                if (v.Type == "slicer") r.Filters.AddRange(v.Dimensions);
                r.Fields.AddRange(v.Measures.Concat(v.Dimensions));
            }
            r.Pages.Add(page);
        }
        foreach (var f in Filters(root?["filters"]?.ToString())) r.Filters.Add(f);
        try
        {
            var cfg = JsonNode.Parse(root?["config"]?.ToString() ?? "{}");
            var theme = cfg?["themeCollection"]?["baseTheme"]?["name"]?.ToString();
            if (!string.IsNullOrEmpty(theme)) r.Notes.Add($"Theme: {theme}.");
        }
        catch { /* no report config */ }
    }

    private static ReferenceVisual PbiVisual(JsonNode single, double x, double y, double w, double h, ReferencePage page)
    {
        var type = single["visualType"]?.ToString() ?? "";
        var v = new ReferenceVisual
        {
            SourceType = type,
            Type = PbiTypes.TryGetValue(type, out var t) ? t : "column",
            X = page.Width > 0 ? x / page.Width : 0, Y = page.Height > 0 ? y / page.Height : 0,
            W = page.Width > 0 ? w / page.Width : 0, H = page.Height > 0 ? h / page.Height : 0,
            Title = Literal(single["vcObjects"]?["title"]?[0]?["properties"]?["text"]),
        };
        // projections: role -> fields (legacy) or queryState: role -> projections (PBIR)
        var projections = single["projections"] as JsonObject;
        if (projections != null)
            foreach (var (role, list) in projections)
                foreach (var p in list?.AsArray() ?? new JsonArray())
                    Add(v, role, p?["queryRef"]?.ToString());
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var isMeasure = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var sel in single["prototypeQuery"]?["Select"]?.AsArray() ?? new JsonArray())
        {
            var name = sel?["Name"]?.ToString();
            var display = sel?["NativeReferenceName"]?.ToString();
            if (name != null && display != null) names[name] = display;
            if (name != null) isMeasure[name] = sel?["Measure"] != null || sel?["Aggregation"] != null;
        }
        // the query says which fields are measures and which are columns; a slicer's fields are always columns
        if (isMeasure.Count > 0 || v.Type == "slicer")
        {
            var everything = v.Measures.Concat(v.Dimensions).ToList();
            v.Measures = everything.Where(f => v.Type != "slicer" && (isMeasure.TryGetValue(f, out var me) ? me : v.Measures.Contains(f))).ToList();
            v.Dimensions = everything.Where(f => !v.Measures.Contains(f)).ToList();
        }
        v.Measures = v.Measures.Select(m => names.TryGetValue(m, out var d) ? Pretty(m, d) : Readable(m)).Distinct().ToList();
        v.Dimensions = v.Dimensions.Select(m => names.TryGetValue(m, out var d) ? Pretty(m, d) : Readable(m)).Distinct().ToList();
        return v;
    }

    private static string Pretty(string queryRef, string display)
    {
        var agg = Regex.Match(queryRef, @"^(\w+)\(");
        return agg.Success && !display.Contains(agg.Groups[1].Value, StringComparison.OrdinalIgnoreCase) ? $"{agg.Groups[1].Value} of {display}" : display;
    }

    private static void Add(ReferenceVisual v, string role, string? field)
    {
        if (string.IsNullOrWhiteSpace(field)) return;
        if (MeasureRoles.Contains(role) || Regex.IsMatch(field, @"^\w+\(")) v.Measures.Add(field);
        else v.Dimensions.Add(field);
    }

    private static void ReadPbir(DashboardReference r, ZipArchive zip, List<ZipArchiveEntry> pageJsons)
    {
        foreach (var pj in pageJsons)
        {
            var pnode = JsonNode.Parse(Text(pj));
            var page = new ReferencePage { Name = pnode?["displayName"]?.ToString() ?? "Page", Width = Num(pnode?["width"]) ?? 1280, Height = Num(pnode?["height"]) ?? 720 };
            var folder = pj.FullName[..pj.FullName.LastIndexOf('/')] + "/visuals/";
            foreach (var ve in zip.Entries.Where(e => e.FullName.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith("visual.json", StringComparison.OrdinalIgnoreCase)))
            {
                var vn = JsonNode.Parse(Text(ve));
                var visual = vn?["visual"];
                if (visual == null) continue;
                var pos = vn?["position"];
                var v = new ReferenceVisual
                {
                    SourceType = visual["visualType"]?.ToString(),
                    Type = PbiTypes.TryGetValue(visual["visualType"]?.ToString() ?? "", out var t) ? t : "column",
                    X = (Num(pos?["x"]) ?? 0) / page.Width, Y = (Num(pos?["y"]) ?? 0) / page.Height,
                    W = (Num(pos?["width"]) ?? 0) / page.Width, H = (Num(pos?["height"]) ?? 0) / page.Height,
                    Title = Literal(visual["visualContainerObjects"]?["title"]?[0]?["properties"]?["text"]) ?? Literal(vn?["visualContainerObjects"]?["title"]?[0]?["properties"]?["text"]),
                };
                if (visual["query"]?["queryState"] is JsonObject state)
                    foreach (var (role, node) in state)
                        foreach (var p in node?["projections"]?.AsArray() ?? new JsonArray())
                            Add(v, role, p?["nativeQueryRef"]?.ToString() ?? p?["displayName"]?.ToString() ?? p?["queryRef"]?.ToString());
                if (v.Type == "slicer") { v.Dimensions.AddRange(v.Measures); v.Measures.Clear(); }
                page.Visuals.Add(v);
                if (v.Type == "slicer") r.Filters.AddRange(v.Dimensions);
                r.Fields.AddRange(v.Measures.Concat(v.Dimensions));
            }
            r.Pages.Add(page);
        }
    }

    private static void ReadModelSchema(DashboardReference r, string json)
    {
        try
        {
            foreach (var table in JsonNode.Parse(json)?["model"]?["tables"]?.AsArray() ?? new JsonArray())
            {
                var tname = table?["name"]?.ToString() ?? "";
                if (tname.StartsWith("LocalDateTable_") || tname.StartsWith("DateTableTemplate_")) continue;
                foreach (var m in table?["measures"]?.AsArray() ?? new JsonArray())
                {
                    var expr = m?["expression"] is JsonArray lines ? string.Join("\n", lines.Select(l => l?.ToString())) : m?["expression"]?.ToString() ?? "";
                    r.Measures.Add(new ReferenceMeasure { Name = m?["name"]?.ToString() ?? "", Expression = expr.Trim(), Language = "dax" });
                }
                foreach (var c in table?["columns"]?.AsArray() ?? new JsonArray())
                    if (c?["name"]?.ToString() is { } cn && !cn.StartsWith("RowNumber")) r.Fields.Add($"{tname}.{cn}");
            }
        }
        catch (JsonException) { /* not readable */ }
    }

    private static void ReadTmdl(DashboardReference r, string text)
    {
        var lines = text.Replace("\r", "").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var m = Regex.Match(lines[i], @"^(\s*)measure\s+'?([^'=]+?)'?\s*=\s*(.*)$");
            if (!m.Success) continue;
            var indent = m.Groups[1].Value.Length;
            var expr = new StringBuilder(m.Groups[3].Value.Trim());
            while (i + 1 < lines.Length && (lines[i + 1].Trim().Length == 0 || lines[i + 1].Length - lines[i + 1].TrimStart().Length > indent + 1)
                   && !Regex.IsMatch(lines[i + 1].Trim(), @"^(formatString|displayFolder|lineageTag|annotation|description)\b"))
                expr.Append('\n').Append(lines[++i].Trim());
            r.Measures.Add(new ReferenceMeasure { Name = m.Groups[2].Value.Trim(), Expression = expr.ToString().Trim(), Language = "dax" });
        }
    }

    private static IEnumerable<string> Filters(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) yield break;
        JsonNode? node;
        try { node = JsonNode.Parse(json); } catch { yield break; }
        foreach (var f in node?.AsArray() ?? new JsonArray())
        {
            var col = f?["expression"]?["Column"]?["Property"]?.ToString() ?? f?["expression"]?["Measure"]?["Property"]?.ToString();
            if (!string.IsNullOrWhiteSpace(col)) yield return col;
        }
    }

    private static string? Literal(JsonNode? text)
    {
        var raw = text?["expr"]?["Literal"]?["Value"]?.ToString();
        return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim().Trim('\'');
    }

    private static double? Num(JsonNode? n) => n == null ? null : double.TryParse(n.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;

    // =================================================================================================================
    // Tableau
    // =================================================================================================================

    public static DashboardReference ReadTableau(string fileName, Stream content)
    {
        XDocument doc;
        if (fileName.EndsWith(".twbx", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = new ZipArchive(content, ZipArchiveMode.Read);
            var twb = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".twb", StringComparison.OrdinalIgnoreCase))
                      ?? throw new InvalidDataException("No workbook (.twb) inside this .twbx.");
            using var s = twb.Open();
            doc = XDocument.Load(s);
        }
        else doc = XDocument.Load(content);

        var r = new DashboardReference { FileName = fileName, Kind = "tableau", Title = Path.GetFileNameWithoutExtension(fileName) };
        // fields: internal names ([Calculation_123]) -> captions, and calculated fields' formulas
        var captions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ds in doc.Descendants("datasources").Elements("datasource").Where(d => (string?)d.Attribute("name") != "Parameters"))
            foreach (var col in ds.Elements("column"))
            {
                var name = ((string?)col.Attribute("name") ?? "").Trim('[', ']');
                var caption = (string?)col.Attribute("caption") ?? name;
                if (name.Length > 0) captions[name] = caption;
                r.Fields.Add(caption);
                var formula = (string?)col.Element("calculation")?.Attribute("formula");
                if (!string.IsNullOrWhiteSpace(formula) && (string?)col.Element("calculation")?.Attribute("class") != "categorical-bin")
                    r.Measures.Add(new ReferenceMeasure { Name = caption, Expression = Regex.Replace(formula, @"\[(Calculation_\d+)\]", m => "[" + (captions.TryGetValue(m.Groups[1].Value, out var c) ? c : m.Groups[1].Value) + "]"), Language = "tableau" });
            }
        string Field(string raw) => captions.TryGetValue(raw, out var c) ? c : raw;

        var sheets = new Dictionary<string, ReferenceVisual>(StringComparer.OrdinalIgnoreCase);
        foreach (var ws in doc.Descendants("worksheets").Elements("worksheet"))
        {
            var name = (string?)ws.Attribute("name") ?? "Sheet";
            var table = ws.Element("table");
            var rows = (string?)table?.Element("rows") ?? "";
            var cols = (string?)table?.Element("cols") ?? "";
            var mark = (string?)table?.Descendants("mark").FirstOrDefault()?.Attribute("class") ?? "Automatic";
            var enc = table?.Descendants("encodings").Elements().Select(e => (string?)e.Attribute("column") ?? "").ToList() ?? new();
            var refs = Refs(rows).Select(x => (x, shelf: "rows")).Concat(Refs(cols).Select(x => (x, shelf: "cols"))).Concat(enc.SelectMany(Refs).Select(x => (x, shelf: "marks"))).ToList();
            var v = new ReferenceVisual { SourceType = mark, Title = TableauTitle(ws) ?? name, Notes = $"worksheet \"{name}\"" };
            foreach (var (f, shelf) in refs)
            {
                var label = (f.Agg is "none" or "" ? "" : AggWord(f.Agg) + " ") + Field(f.Field);
                if (f.Kind == "qk" && f.Agg is not ("none" or "")) v.Measures.Add(label.Trim());
                else v.Dimensions.Add(Field(f.Field) + (f.Agg is "yr" or "tyr" ? " (year)" : f.Agg is "mn" or "tmn" ? " (month)" : f.Agg is "qr" or "tqr" ? " (quarter)" : f.Agg is "dy" or "tdy" ? " (day)" : f.Agg is "wk" or "twk" ? " (week)" : ""));
            }
            v.Measures = v.Measures.Distinct().ToList();
            v.Dimensions = v.Dimensions.Where(d => !d.Contains("Measure Names") && !d.Contains("Measure Values")).Distinct().ToList();
            var hasDate = refs.Any(x => x.x.Agg is "yr" or "mn" or "qr" or "dy" or "wk" or "tyr" or "tmn" or "tqr" or "tdy" or "twk");
            var geo = refs.Any(x => Regex.IsMatch(x.x.Field + " " + Field(x.x.Field), @"latitude|longitude|\blat\b|\blon\b|_lat\b|_lon\b|_lng\b", RegexOptions.IgnoreCase)) || mark == "Multipolygon";
            if (geo)
            {
                v.Measures = v.Measures.Where(m => !Regex.IsMatch(m, @"latitude|longitude|\blat\b|\blon\b|\blng\b", RegexOptions.IgnoreCase)).ToList();
                v.Notes += "; plotted on a map by location";
            }
            v.Type = mark switch
            {
                "Line" => "line",
                "Area" => "area",
                "Pie" => "pie",
                "Bar" => refs.Any(x => x.shelf == "rows" && x.x.Kind != "qk") ? "bar" : "column",
                "Square" => v.Dimensions.Count >= 2 ? "heatmap" : "treemap",
                "Circle" or "Shape" => geo ? "map" : v.Measures.Count >= 2 ? "scatter" : "column",
                "Multipolygon" or "Polygon" => "map",
                "Text" => v.Dimensions.Count == 0 ? "kpi" : "table",
                "GanttBar" => "bar",
                _ => geo ? "map" : v.Dimensions.Count == 0 && v.Measures.Count > 0 ? "kpi" : hasDate ? "line" : v.Dimensions.Count > 0 ? "column" : "table",
            };
            foreach (var flt in ws.Descendants("filter"))
            {
                var col = (string?)flt.Attribute("column");
                foreach (var f in Refs(col ?? "")) r.Filters.Add(Field(f.Field));
            }
            sheets[name] = v;
        }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var db in doc.Descendants("dashboards").Elements("dashboard"))
        {
            var page = new ReferencePage { Name = (string?)db.Attribute("name") ?? "Dashboard" };
            var zones = db.Descendants("zone").ToList();
            var root = zones.FirstOrDefault();
            double W = Dbl(root?.Attribute("w")) is > 0 and var ww ? ww : 100000, H = Dbl(root?.Attribute("h")) is > 0 and var hh ? hh : 100000;
            page.Width = Dbl(db.Element("size")?.Attribute("maxwidth")) ?? 1200;
            page.Height = Dbl(db.Element("size")?.Attribute("maxheight")) ?? 800;
            foreach (var z in zones)
            {
                var zname = (string?)z.Attribute("name");
                var ztype = (string?)z.Attribute("type-v2") ?? (string?)z.Attribute("type") ?? "";
                if (ztype is "filter" or "paramctrl" && (string?)z.Attribute("param") is { } param)
                    foreach (var f in Refs(param)) r.Filters.Add(Field(f.Field));
                if (zname == null || !sheets.TryGetValue(zname, out var sheet) || ztype is "filter" or "color" or "size" or "legend" or "paramctrl" or "title") continue;
                var v = Copy(sheet);
                v.X = (Dbl(z.Attribute("x")) ?? 0) / W; v.Y = (Dbl(z.Attribute("y")) ?? 0) / H;
                v.W = (Dbl(z.Attribute("w")) ?? 0) / W; v.H = (Dbl(z.Attribute("h")) ?? 0) / H;
                page.Visuals.Add(v);
                used.Add(zname);
            }
            if (page.Visuals.Count > 0) r.Pages.Add(page);
        }
        // worksheets on no dashboard: one page of them, stacked
        var loose = sheets.Where(kv => !used.Contains(kv.Key)).ToList();
        if (loose.Count > 0 && r.Pages.Count == 0)
        {
            var page = new ReferencePage { Name = "Sheets", Width = 1200, Height = 800 };
            var i = 0;
            foreach (var (_, s) in loose)
            {
                var v = Copy(s);
                v.X = i % 2 * 0.5; v.Y = i / 2 * 0.34; v.W = 0.5; v.H = 0.33; i++;
                page.Visuals.Add(v);
            }
            r.Pages.Add(page);
        }
        foreach (var c in doc.Descendants("color-palette").Elements("color").Select(e => e.Value.Trim()).Where(c => Regex.IsMatch(c, "^#[0-9a-fA-F]{6}$")).Take(10)) r.Colors.Add(c);
        if (r.Pages.Count == 0) throw new InvalidDataException("No worksheets or dashboards found in this Tableau workbook.");
        r.Filters = r.Filters.Where(f => !string.IsNullOrWhiteSpace(f) && !f.StartsWith(":")).Distinct().ToList();
        return r;
    }

    private record struct TabRef(string Agg, string Field, string Kind);

    /// <summary>"[federated.x].[sum:Sales:qk]" -> (sum, Sales, qk)</summary>
    private static IEnumerable<TabRef> Refs(string shelf)
    {
        foreach (Match m in Regex.Matches(shelf ?? "", @"\[(\w+):([^:\]]+):(\w+)(?::\d+)?\]"))
            yield return new TabRef(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
    }

    private static string AggWord(string agg) => agg switch
    {
        "sum" => "Sum of", "avg" => "Average", "cnt" => "Count of", "ctd" => "Distinct count of", "min" => "Min", "max" => "Max", "med" => "Median", "usr" => "",
        _ => agg,
    };

    private static string? TableauTitle(XElement ws)
    {
        var runs = ws.Element("layout-options")?.Element("title")?.Descendants("run").Select(x => x.Value).ToList();
        var t = runs is { Count: > 0 } ? string.Concat(runs).Trim() : null;
        return string.IsNullOrWhiteSpace(t) || t.Contains("<Sheet Name>") ? null : Regex.Replace(t, @"<[^>]+>", "").Trim();
    }

    private static ReferenceVisual Copy(ReferenceVisual s) => new()
    {
        Type = s.Type, SourceType = s.SourceType, Title = s.Title, Measures = s.Measures.ToList(), Dimensions = s.Dimensions.ToList(), Notes = s.Notes,
    };

    private static double? Dbl(XAttribute? a) => a != null && double.TryParse(a.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;

    // =================================================================================================================
    // A picture of a dashboard (screenshot, PDF): Claude reads it into the same shape
    // =================================================================================================================

    public const string VisionPrompt = @"You are reading a picture of a business dashboard (Power BI, Tableau, Looker, Excel or similar) so it can be rebuilt on other data.
Describe exactly what is on it. Return JSON only (no prose, no code fences):
{
  ""title"": ""the dashboard's title, or null"",
  ""pages"": [ { ""name"": ""the page or tab name (or 'Overview')"", ""visuals"": [
     { ""type"": ""kpi|line|area|column|bar|stacked|combo|pie|donut|table|matrix|map|scatter|heatmap|treemap|gauge|funnel|waterfall|slicer|text|image"",
       ""title"": ""its title as printed"",
       ""measures"": [""what each number or series measures, in the dashboard's words, e.g. 'Revenue', 'Avg Order Value'""],
       ""dimensions"": [""what it is broken down by: axis, legend, rows, e.g. 'Month', 'Region'""],
       ""x"": 0.0, ""y"": 0.0, ""w"": 0.25, ""h"": 0.2,
       ""notes"": ""anything that matters to rebuild it: shown values, top-N, sorting, a target line, % of total, comparison to last year"" } ] } ],
  ""filters"": [""filter / slicer names shown, e.g. 'Year', 'Region'""],
  ""colors"": [""#hex colours used for data series, most used first""],
  ""notes"": [""layout or style notes worth keeping, e.g. 'dark theme', 'KPI row across the top'""]
}
Rules: x, y, w, h are fractions (0-1) of the page's width and height, measured from the top-left. List every visual, KPI cards included, top to bottom then left to right. Read titles and labels exactly as printed. A slicer or filter control is type 'slicer'. If there are several pages or tabs in the file, list each.";

    public static DashboardReference FromVision(string fileName, string kind, string json)
    {
        var text = Regex.Replace(json.Trim(), @"^```\w*\s*|\s*```$", "");
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) throw new InvalidDataException("Couldn't read a dashboard in this picture.");
        var node = JsonNode.Parse(text[start..(end + 1)]);
        var r = new DashboardReference { FileName = fileName, Kind = kind, Title = node?["title"]?.ToString() };
        foreach (var p in node?["pages"]?.AsArray() ?? new JsonArray())
        {
            var page = new ReferencePage { Name = p?["name"]?.ToString() ?? "Overview", Width = 1, Height = 1 };
            foreach (var v in p?["visuals"]?.AsArray() ?? new JsonArray())
                page.Visuals.Add(new ReferenceVisual
                {
                    Type = (v?["type"]?.ToString() ?? "column").ToLowerInvariant(),
                    Title = v?["title"]?.ToString(),
                    Measures = v?["measures"]?.AsArray().Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToList() ?? new(),
                    Dimensions = v?["dimensions"]?.AsArray().Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToList() ?? new(),
                    X = Num(v?["x"]) ?? 0, Y = Num(v?["y"]) ?? 0, W = Num(v?["w"]) ?? 0.3, H = Num(v?["h"]) ?? 0.25,
                    Notes = v?["notes"]?.ToString(),
                });
            r.Pages.Add(page);
        }
        r.Filters = node?["filters"]?.AsArray().Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToList() ?? new();
        r.Colors = node?["colors"]?.AsArray().Select(x => x?.ToString() ?? "").Where(x => Regex.IsMatch(x, "^#[0-9a-fA-F]{6}$")).ToList() ?? new();
        r.Notes = node?["notes"]?.AsArray().Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToList() ?? new();
        if (r.Pages.Sum(p => p.Visuals.Count) == 0) throw new InvalidDataException("Couldn't find dashboard visuals in this picture.");
        return r;
    }
}
