using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Services.CodeMaps;

public sealed record MapDiagram(string Source, string Svg, string Description);
public sealed record MapPage(string Key, string Title, string Html, List<string> Sources, string SourcesHash, MapDiagram? Diagram);

/// <summary>
/// Turns a repository's files into map pages: architecture, one page per top-level module, and main flows.
/// The text comes from the code's own structure; nothing is run and nothing is sent to a model.
/// </summary>
public static class CodeAnalyzer
{
    private static readonly string[] Code = { ".cs", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".py", ".go", ".java", ".kt", ".rb", ".rs", ".php", ".swift", ".scala", ".sql", ".sh" };
    private static readonly Regex Declared = new(@"^\s*(?:export\s+)?(?:default\s+)?(?:(?:public|internal|abstract|sealed|static|partial|async|pub)\s+)*(?:class|interface|record|struct|enum|function|def|func|fn|trait|type)\s+([A-Za-z_]\w+)", RegexOptions.Multiline | RegexOptions.NonBacktracking);
    private static readonly Regex Imports = new(@"^\s*(?:import|from|using|require|use|#include)\b[^\n]*|\brequire\([^)\n]*\)", RegexOptions.Multiline | RegexOptions.NonBacktracking);
    private static readonly Regex Entry = new(@"(^|/)(program|main|index|app|server|startup|__main__|cli|routes?)\.[a-z]+$|controller\.[a-z]+$", RegexOptions.IgnoreCase);
    private const string Root = "(root)";

    public static bool WantsText(string path) =>
        (Code.Contains(Path.GetExtension(path).ToLowerInvariant()) || Path.GetFileName(path).StartsWith("README", StringComparison.OrdinalIgnoreCase))
        && !path.Split('/').Any(p => p is "node_modules" or "vendor" or "dist" or "bin" or "obj" or ".git");

    private static string ModuleOf(string path) => path.Contains('/') ? path[..path.IndexOf('/')] : Root;
    private static string E(string s) => WebUtility.HtmlEncode(s);

    private static string Hash(IEnumerable<RepoFile> files) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', files.OrderBy(f => f.Path, StringComparer.Ordinal).Select(f => f.Path + ":" + f.Sha)))));

    private static string? Readme(IEnumerable<RepoFile> files, string folder)
    {
        var readme = files.FirstOrDefault(f => f.Text != null && ModuleOf(f.Path) == folder && Path.GetFileName(f.Path).StartsWith("README", StringComparison.OrdinalIgnoreCase)
                                               && f.Path.Count(c => c == '/') == (folder == Root ? 0 : 1));
        var line = readme?.Text!.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith('#') && !l.StartsWith('!') && !l.StartsWith('['));
        return line == null || ValuePulse.Backend.API.Services.Memory.SecretScan.Find(line) != null ? null : line.Length > 300 ? line[..300] + "…" : line;
    }

    private static string FileList(List<string> paths) =>
        "<h2>Source files</h2><ul>" + string.Concat(paths.Take(100).Select(p => $"<li><code>{E(p)}</code></li>"))
        + (paths.Count > 100 ? $"<li>and {paths.Count - 100} more</li>" : "") + "</ul>";

    public static List<MapPage> Analyze(IReadOnlyList<RepoFile> all)
    {
        var files = all.Where(f => !f.Path.StartsWith('.')).ToList();
        var modules = files.GroupBy(f => ModuleOf(f.Path)).Where(g => g.Key != Root)
            .OrderByDescending(g => g.Count()).Take(40).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList());
        var names = modules.Keys.ToList();

        // a module uses another when one of its import lines names it
        var uses = names.ToDictionary(n => n, n =>
        {
            var lines = string.Join('\n', modules[n].Where(f => f.Text != null).SelectMany(f => Imports.Matches(f.Text!).Select(m => m.Value)));
            return names.Where(o => o != n && Regex.IsMatch(lines, $@"(?<![A-Za-z0-9_]){Regex.Escape(o)}(?![A-Za-z0-9_])", RegexOptions.IgnoreCase)).ToList();
        });

        var pages = new List<MapPage>();
        var summaries = new StringBuilder();
        foreach (var name in names)
        {
            var mine = modules[name];
            var kinds = string.Join(", ", mine.GroupBy(f => Path.GetExtension(f.Path).ToLowerInvariant()).Where(g => g.Key.Length > 0)
                .OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Count()} {g.Key}"));
            var about = Readme(mine, name);
            summaries.Append($"<li><strong>{E(name)}</strong>: {E(about ?? $"{mine.Count} files")}</li>");
            var html = new StringBuilder($"<p>{E(about ?? $"The {name} module.")}</p><p>{mine.Count} files ({E(kinds)}).</p>");
            html.Append("<h2>Depends on</h2><p>").Append(uses[name].Count == 0 ? "No other module." : E(string.Join(", ", uses[name]))).Append("</p>");
            var symbols = mine.Where(f => f.Text != null && !Path.GetFileName(f.Path).StartsWith("README", StringComparison.OrdinalIgnoreCase))
                .Select(f => (f.Path, Names: Declared.Matches(f.Text!).Select(m => m.Groups[1].Value).Distinct().Take(12).ToList()))
                .Where(x => x.Names.Count > 0).OrderBy(x => x.Path, StringComparer.Ordinal).Take(60).ToList();
            if (symbols.Count > 0)
                html.Append("<h2>What it declares</h2><ul>").Append(string.Concat(symbols.Select(s => $"<li><code>{E(s.Path)}</code>: {E(string.Join(", ", s.Names))}</li>"))).Append("</ul>");
            var sources = mine.Select(f => f.Path).OrderBy(p => p, StringComparer.Ordinal).ToList();
            html.Append(FileList(sources));
            pages.Add(new MapPage("module:" + name, "Module: " + name, html.ToString(), sources, Hash(mine), null));
        }

        var edges = names.SelectMany(n => uses[n].Select(o => (From: n, To: o))).ToList();
        var rootFiles = files.Where(f => ModuleOf(f.Path) == Root).ToList();
        var architectureSources = files.Where(f => ModuleOf(f.Path) == Root || Path.GetFileName(f.Path).StartsWith("README", StringComparison.OrdinalIgnoreCase)).ToList();
        var intro = Readme(files, Root) ?? $"This repository has {files.Count} files in {names.Count} modules.";
        pages.Insert(0, new MapPage("architecture", "Architecture",
            $"<p>{E(intro)}</p><h2>Modules</h2><ul>{summaries}</ul><h2>How they depend on each other</h2><ul>"
            + (edges.Count == 0 ? "<li>No dependencies between modules were found.</li>" : string.Concat(edges.Select(x => $"<li>{E(x.From)} uses {E(x.To)}</li>")))
            + "</ul>" + FileList(architectureSources.Count > 0 ? architectureSources.Select(f => f.Path).ToList() : rootFiles.Select(f => f.Path).ToList()),
            architectureSources.Select(f => f.Path).ToList(), Hash(architectureSources), Draw("Architecture", names, edges)));

        var entries = files.Where(f => f.Text != null && Entry.IsMatch(f.Path)).OrderBy(f => f.Path, StringComparer.Ordinal).Take(15).ToList();
        var flow = new StringBuilder("<p>Where work enters the code, and which modules it passes through.</p>");
        var nodes = new List<string>();
        var links = new List<(string From, string To)>();
        if (entries.Count == 0) flow.Append("<p>No entry points were recognised.</p>");
        else flow.Append("<ul>");
        foreach (var f in entries)
        {
            var module = ModuleOf(f.Path);
            var path = new List<string> { module };
            while (path.Count < 6 && uses.TryGetValue(path[^1], out var next) && next.FirstOrDefault(n => !path.Contains(n)) is { } n) path.Add(n);
            flow.Append($"<li><code>{E(f.Path)}</code>: {E(string.Join(" → ", path))}</li>");
            var start = Path.GetFileName(f.Path);
            if (nodes.Count < 20)
            {
                if (!nodes.Contains(start)) nodes.Add(start);
                var previous = start;
                foreach (var step in path)
                {
                    if (!nodes.Contains(step)) nodes.Add(step);
                    if (!links.Contains((previous, step)) && previous != step) links.Add((previous, step));
                    previous = step;
                }
            }
        }
        if (entries.Count > 0) flow.Append("</ul>");
        var entryPaths = entries.Select(f => f.Path).ToList();
        flow.Append(FileList(entryPaths));
        pages.Insert(1, new MapPage("flows", "Main flows", flow.ToString(), entryPaths, Hash(entries), Draw("Main flows", nodes, links)));
        return pages;
    }

    /// <summary>A layered boxes-and-arrows picture, with its source and a description in words.</summary>
    public static MapDiagram? Draw(string title, List<string> nodes, List<(string From, string To)> edges)
    {
        if (nodes.Count == 0) return null;
        var id = nodes.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => "n" + x.i);
        var source = "flowchart TD\n" + string.Concat(nodes.Select(n => $"  {id[n]}[\"{n.Replace('"', '\'')}\"]\n"))
                     + string.Concat(edges.Select(e => $"  {id[e.From]} --> {id[e.To]}\n"));
        var level = nodes.ToDictionary(n => n, _ => 0);
        for (var pass = 0; pass < Math.Min(nodes.Count, 8); pass++)
            foreach (var (from, to) in edges)
                if (level[to] <= level[from] && level[from] < 7) level[to] = level[from] + 1;
        const int w = 200, h = 44, gx = 24, gy = 56, perRow = 5;
        var at = new Dictionary<string, (int X, int Y)>();
        var row = 0;
        foreach (var group in nodes.GroupBy(n => level[n]).OrderBy(g => g.Key))
            foreach (var line in group.Chunk(perRow))
            {
                for (var i = 0; i < line.Length; i++) at[line[i]] = (gx + i * (w + gx), 20 + row * (h + gy));
                row++;
            }
        var width = at.Values.Max(p => p.X) + w + gx;
        var height = at.Values.Max(p => p.Y) + h + 20;
        var svg = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"{height}\" viewBox=\"0 0 {width} {height}\" font-family=\"sans-serif\" font-size=\"13\">");
        svg.Append($"<rect width=\"{width}\" height=\"{height}\" fill=\"#ffffff\"/><defs><marker id=\"a\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\"><path d=\"M0 0L10 5L0 10z\" fill=\"#475569\"/></marker></defs>");
        foreach (var (from, to) in edges)
        {
            var a = at[from]; var b = at[to];
            var down = b.Y >= a.Y;
            svg.Append($"<line x1=\"{a.X + w / 2}\" y1=\"{(down ? a.Y + h : a.Y)}\" x2=\"{b.X + w / 2}\" y2=\"{(down ? b.Y : b.Y + h)}\" stroke=\"#475569\" stroke-width=\"1.5\" marker-end=\"url(#a)\"/>");
        }
        foreach (var n in nodes)
        {
            var p = at[n];
            svg.Append($"<rect x=\"{p.X}\" y=\"{p.Y}\" width=\"{w}\" height=\"{h}\" rx=\"8\" fill=\"#eef2ff\" stroke=\"#4f46e5\"/>");
            svg.Append($"<text x=\"{p.X + w / 2}\" y=\"{p.Y + h / 2 + 5}\" text-anchor=\"middle\" fill=\"#111827\">{E(n.Length > 24 ? n[..23] + "…" : n)}</text>");
        }
        svg.Append("</svg>");
        var description = $"{title} diagram with {nodes.Count} boxes: {string.Join(", ", nodes)}. "
                          + (edges.Count == 0 ? "No arrows." : "Arrows: " + string.Join("; ", edges.Select(e => $"{e.From} to {e.To}")) + ".");
        return new MapDiagram(source, svg.ToString(), description);
    }
}
