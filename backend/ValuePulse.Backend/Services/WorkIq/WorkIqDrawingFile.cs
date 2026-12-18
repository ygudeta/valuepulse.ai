using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// The content of a drawing (<c>.excalidraw</c>): Excalidraw JSON plus our own "valuepulse" block with the Mermaid text
/// and the PNG/SVG the browser rendered for this version. Everything is kept in the file, so each version has its own
/// pictures and no database change is needed. Pure functions: no storage, no access checks.
/// </summary>
public static class WorkIqDrawingFile
{
    public const string Extension = ".excalidraw";
    public const string Kind = "drawing";
    public const int MaxMermaid = 50_000, MaxElements = 5_000;
    public const int MaxFileBytes = 10 * 1024 * 1024, MaxPngBytes = 6 * 1024 * 1024, MaxSvgChars = 3 * 1024 * 1024;

    /// <summary>Flowchart, sequence and class diagrams become editable shapes; other types would be one flat picture.</summary>
    public static void CheckMermaid(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new WorkIqException(400, "The Mermaid text is empty.");
        if (text.Length > MaxMermaid) throw new WorkIqException(400, $"Mermaid text is limited to {MaxMermaid:N0} characters.");
        var lines = text.Replace("\r", "").Split('\n').Select(l => l.Trim()).ToList();
        var i = 0;
        if (lines.FirstOrDefault(l => l.Length > 0) == "---")   // front matter (title, config)
        {
            i = lines.IndexOf("---") + 1;
            while (i < lines.Count && lines[i] != "---") i++;
            i++;
        }
        var first = -1;
        for (; i < lines.Count; i++)
            if (lines[i].Length > 0 && !lines[i].StartsWith("%%")) { first = i; break; }
        var type = first < 0 ? "" : lines[first].Split(' ', '\t', ';')[0];
        if (type is not ("flowchart" or "graph" or "sequenceDiagram" or "classDiagram" or "classDiagram-v2"))
            throw new WorkIqException(400, $"'{(type.Length > 40 ? type[..40] : type)}' diagrams can't become an editable drawing. Use a flowchart, sequence or class diagram.");
        var header = lines[first];
        var inline = header.Contains(';') && header[(header.IndexOf(';') + 1)..].Trim().Length > 0;
        if (!inline && !lines.Skip(first + 1).Any(l => l.Length > 0 && !l.StartsWith("%%")))
            throw new WorkIqException(400, "The diagram has no boxes yet: add at least one line below the diagram type.");
    }

    public static JsonObject New() => new()
    {
        ["type"] = "excalidraw", ["version"] = 2, ["source"] = "valuepulse",
        ["elements"] = new JsonArray(), ["appState"] = new JsonObject(), ["files"] = new JsonObject(),
        ["valuepulse"] = new JsonObject(),
    };

    public static JsonObject Parse(byte[] bytes)
    {
        try
        {
            if (JsonNode.Parse(Encoding.UTF8.GetString(bytes).TrimStart('﻿')) is JsonObject o && o["elements"] is JsonArray)
            {
                if (o["valuepulse"] is not JsonObject) o["valuepulse"] = new JsonObject();
                return o;
            }
        }
        catch (JsonException) { }
        throw new WorkIqException(400, "This file isn't a readable drawing.");
    }

    public static byte[] Bytes(JsonObject doc)
    {
        var bytes = Encoding.UTF8.GetBytes(doc.ToJsonString());
        if (bytes.Length > MaxFileBytes) throw new WorkIqException(413, $"Drawings are limited to {MaxFileBytes / 1024 / 1024} MB.");
        return bytes;
    }

    /// <summary>Takes the elements, app state and embedded files of an Excalidraw JSON an agent or the editor sent.</summary>
    public static void SetScene(JsonObject doc, JsonElement scene)
    {
        const string Bad = "Send Excalidraw JSON: an object with an \"elements\" array, each element with an id and a type.";
        if (scene.ValueKind != JsonValueKind.Object || !scene.TryGetProperty("elements", out var els) || els.ValueKind != JsonValueKind.Array)
            throw new WorkIqException(400, Bad);
        if (els.GetArrayLength() > MaxElements) throw new WorkIqException(400, $"A drawing holds at most {MaxElements:N0} elements.");
        foreach (var e in els.EnumerateArray())
            if (e.ValueKind != JsonValueKind.Object || Str(e, "id") == null || Str(e, "type") == null) throw new WorkIqException(400, Bad);
        doc["elements"] = JsonNode.Parse(els.GetRawText());
        foreach (var key in new[] { "appState", "files" })
            doc[key] = scene.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Object ? JsonNode.Parse(v.GetRawText()) : new JsonObject();
    }

    private static string? Str(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static string? Mermaid(JsonObject doc) => Text(doc["valuepulse"]?["mermaid"]);
    /// <summary>Mermaid text that nobody's browser has turned into shapes yet.</summary>
    public static bool Pending(JsonObject doc) => doc["valuepulse"]?["pending"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    public static void SetMermaid(JsonObject doc, string mermaid)
    {
        CheckMermaid(mermaid);
        var meta = (JsonObject)doc["valuepulse"]!;
        meta["mermaid"] = mermaid;
        meta["pending"] = true;       // shapes people placed stay; the browser merges the new text on next open
        meta.Remove("png"); meta.Remove("svg");
    }

    /// <summary>Stores (or drops) the pictures of this version. Only ever the ones sent with this save.</summary>
    public static void SetRenders(JsonObject doc, string? pngBase64, string? svg)
    {
        var meta = (JsonObject)doc["valuepulse"]!;
        meta.Remove("png"); meta.Remove("svg");
        if (!string.IsNullOrEmpty(pngBase64))
        {
            byte[] png;
            try { png = Convert.FromBase64String(pngBase64); }
            catch (FormatException) { throw new WorkIqException(400, "png must be base64."); }
            CheckPng(png);
            meta["png"] = pngBase64;
        }
        if (!string.IsNullOrEmpty(svg)) { CheckSvg(svg); meta["svg"] = svg; }
    }

    public static void CheckPng(byte[] png)
    {
        if (png.Length > MaxPngBytes) throw new WorkIqException(413, "The picture is too large.");
        if (png.Length < 33 || !png.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            throw new WorkIqException(400, "That isn't a PNG picture.");
        var (w, h) = PngSize(png);
        if (w <= 0 || h <= 0 || w > 20_000 || h > 20_000) throw new WorkIqException(400, "The picture's size isn't usable.");
    }

    public static (int Width, int Height) PngSize(byte[] png) =>
        (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)),
         System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));

    /// <summary>A CSS url() that points anywhere but inside the file or at embedded data.</summary>
    private static readonly System.Text.RegularExpressions.Regex OutsideUrl = new(
        @"url\(\s*(?![\s""']*(#|data:))", System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));

    /// <summary>
    /// CSS that can fetch without url(): image-set(), image(), cross-fade() and @import take a plain string address.
    /// None of them is needed for a drawing, so they are refused whatever they point at.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex FetchingCss = new(
        @"@import|(?<![\w-])(-[a-z]+-)?(image-set|image|cross-fade)\s*\(", System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));

    /// <summary>An SVG is a document that can run script: refuse anything that could, whoever saved it.</summary>
    public static void CheckSvg(string svg)
    {
        const string Bad = "That SVG can't be stored: it isn't a plain picture.";
        if (svg.Length > MaxSvgChars) throw new WorkIqException(413, "The picture is too large.");
        XDocument x;
        try
        {
            var safe = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = System.Xml.XmlReader.Create(new StringReader(svg), safe);
            x = XDocument.Load(reader);
        }
        catch (System.Xml.XmlException) { throw new WorkIqException(400, Bad); }
        if (x.Root?.Name.LocalName != "svg") throw new WorkIqException(400, Bad);
        if (x.DescendantNodes().OfType<XProcessingInstruction>().Any()) throw new WorkIqException(400, Bad);
        foreach (var e in x.Descendants())
        {
            // styles may only use what's inside the file (the editor embeds its fonts): no imports, no fetched url().
            // Fail closed: a CSS escape (u\72l(, url(https\://...) hides an address from these checks, so a backslash
            // is refused in a <style> element and in every attribute (style="..." and presentation attributes alike).
            var css = e.Name.LocalName.Equals("style", StringComparison.OrdinalIgnoreCase) ? e.Value : "";
            foreach (var a in e.Attributes().Where(a => !a.IsNamespaceDeclaration)) css += " " + a.Value;
            if (css.Contains('\\') || FetchingCss.IsMatch(css) || OutsideUrl.IsMatch(css)) throw new WorkIqException(400, Bad);
            if (e.Name.LocalName.ToLowerInvariant() is "script" or "foreignobject" or "iframe" or "embed" or "object" or "set" or "animate"
                or "animatemotion" or "animatetransform" or "discard" or "handler" or "listener" or "link" or "audio" or "video" or "base")
                throw new WorkIqException(400, Bad);
            foreach (var a in e.Attributes())
            {
                if (a.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase)) throw new WorkIqException(400, Bad);
                if (a.Name.LocalName != "href") continue;
                var v = a.Value.Trim();
                // inside the file, or an embedded picture: never a link that fetches or runs something
                if (!v.StartsWith('#') && !v.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) throw new WorkIqException(400, Bad);
            }
        }
    }

    public static byte[]? Png(JsonObject doc)
    {
        if (Pending(doc) || Text(doc["valuepulse"]?["png"]) is not { } b) return null;
        try { return Convert.FromBase64String(b); }
        catch (FormatException) { return null; }   // an uploaded file can hold anything
    }
    public static string? Svg(JsonObject doc) => !Pending(doc) ? Text(doc["valuepulse"]?["svg"]) : null;

    private static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>The boxes, connections and notes in words: the alternative text on screen, in documents and for agents.</summary>
    public static string Describe(JsonObject doc)
    {
        var live = ((JsonArray)doc["elements"]!).OfType<JsonObject>()
            .Where(e => !(e["isDeleted"] is JsonValue d && d.TryGetValue<bool>(out var gone) && gone)).ToList();
        if (live.Count == 0)
            return Pending(doc) ? "Not drawn yet. Open it in WorkIQ to draw it from its Mermaid text." : "An empty drawing.";

        static string Clean(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var labels = live.Where(e => Text(e["type"]) == "text" && Text(e["containerId"]) != null)
            .GroupBy(e => Text(e["containerId"])!)
            .ToDictionary(g => g.Key, g => Clean(string.Join(' ', g.Select(e => Text(e["text"]) ?? ""))));
        string Label(string? id) => id != null && labels.TryGetValue(id, out var l) && l.Length > 0 ? l : "an unnamed box";

        var boxes = live.Where(e => Text(e["type"]) is "rectangle" or "ellipse" or "diamond").Select(e => Label(Text(e["id"]))).ToList();
        var links = live.Where(e => Text(e["type"]) == "arrow").Select(a =>
        {
            var from = Text((a["startBinding"] as JsonObject)?["elementId"]);
            var to = Text((a["endBinding"] as JsonObject)?["elementId"]);
            var name = Text(a["id"]) is { } id && labels.TryGetValue(id, out var l) ? $" ({l})" : "";
            return from == null && to == null ? $"an unconnected arrow{name}" : $"{Label(from)} to {Label(to)}{name}";
        }).ToList();
        var notes = live.Where(e => Text(e["type"]) == "text" && Text(e["containerId"]) == null)
            .Select(e => Clean(Text(e["text"]) ?? "")).Where(t => t.Length > 0).ToList();

        var parts = new List<string>();
        if (boxes.Count > 0) parts.Add($"{boxes.Count} {(boxes.Count == 1 ? "box" : "boxes")}: {string.Join(", ", boxes)}.");
        if (links.Count > 0) parts.Add($"Connections: {string.Join("; ", links)}.");
        if (notes.Count > 0) parts.Add($"Text: {string.Join("; ", notes)}.");
        if (Pending(doc)) parts.Add("Newer Mermaid text is waiting to be drawn.");
        // never cut short: every box and connection must be named (the element and file limits bound the length)
        return parts.Count > 0 ? string.Join(' ', parts) : "A freehand drawing.";
    }
}
