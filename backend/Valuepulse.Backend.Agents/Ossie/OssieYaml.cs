using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Valuepulse.Backend.Agents.Ossie;

/// <summary>Thrown when Ossie text is not a single, well-formed YAML/JSON document.</summary>
public sealed class OssieParseException : Exception
{
    public int? Line { get; }
    public int? Column { get; }
    public OssieParseException(string message, int? line = null, int? column = null, Exception? inner = null) : base(message, inner)
    {
        Line = line;
        Column = column;
    }
}

/// <summary>
/// YAML ⇄ JSON for Ossie documents. Ossie is defined over JSON values, so YAML is read with the YAML 1.2 core schema
/// (unquoted true/false/null/numbers are typed, everything quoted is a string) and written so that no string can be
/// read back as a boolean, number or date (the spec's "quote defensively" rule).
/// </summary>
public static class OssieYaml
{
    // ------------------------------------------------------------------ read

    /// <summary>Parses YAML (or JSON, which is YAML) into a JSON tree. Throws <see cref="OssieParseException"/>.</summary>
    public static JsonNode? ToJson(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new OssieParseException("The document is empty.");
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(text));
        }
        catch (YamlException ex)
        {
            var line = (int)ex.Start.Line;
            var col = (int)ex.Start.Column;
            var msg = ex.InnerException?.Message ?? ex.Message;
            throw new OssieParseException($"YAML syntax error at line {line}, column {col}: {msg}", line, col, ex);
        }
        catch (Exception ex)
        {
            throw new OssieParseException("YAML could not be read: " + ex.Message, null, null, ex);
        }

        if (stream.Documents.Count == 0) throw new OssieParseException("The document is empty.");
        if (stream.Documents.Count > 1)
            throw new OssieParseException("Each Ossie document holds exactly one semantic model; found several YAML documents (---). Split them into separate documents.");
        return Convert(stream.Documents[0].RootNode, 0);
    }

    private static JsonNode? Convert(YamlNode node, int depth)
    {
        if (depth > 256) throw new OssieParseException("The document is nested too deeply.");
        switch (node)
        {
            case YamlMappingNode map:
                var obj = new JsonObject();
                foreach (var (k, v) in map.Children)
                {
                    if (k is not YamlScalarNode ks) throw new OssieParseException($"Only text keys are allowed (line {k.Start.Line}).", (int)k.Start.Line, (int)k.Start.Column);
                    var key = ks.Value ?? "";
                    if (obj.ContainsKey(key)) throw new OssieParseException($"Duplicate key '{key}' at line {k.Start.Line}.", (int)k.Start.Line, (int)k.Start.Column);
                    obj[key] = Convert(v, depth + 1);
                }
                return obj;
            case YamlSequenceNode seq:
                var arr = new JsonArray();
                foreach (var item in seq.Children) arr.Add(Convert(item, depth + 1));
                return arr;
            case YamlScalarNode scalar:
                return Scalar(scalar);
            default:
                return null;
        }
    }

    private static readonly Regex Int = new(@"^[-+]?[0-9]+$", RegexOptions.Compiled);
    private static readonly Regex Hex = new(@"^0x[0-9a-fA-F]+$", RegexOptions.Compiled);
    private static readonly Regex Float = new(@"^[-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?$", RegexOptions.Compiled);

    private static JsonNode? Scalar(YamlScalarNode s)
    {
        var v = s.Value ?? "";
        if (s.Style != ScalarStyle.Plain && s.Style != ScalarStyle.Any) return JsonValue.Create(v);
        // explicit tag (!!str) keeps it a string
        if (!s.Tag.IsEmpty && s.Tag.Value is "tag:yaml.org,2002:str" or "!") return JsonValue.Create(v);
        switch (v)
        {
            case "" or "~" or "null" or "Null" or "NULL": return null;
            case "true" or "True" or "TRUE": return JsonValue.Create(true);
            case "false" or "False" or "FALSE": return JsonValue.Create(false);
        }
        if (Int.IsMatch(v))
        {
            if (long.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l)) return JsonValue.Create(l);
            if (decimal.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var big)) return JsonValue.Create(big);
        }
        if (Hex.IsMatch(v) && long.TryParse(v[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h)) return JsonValue.Create(h);
        if (Float.IsMatch(v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d))
            return JsonValue.Create(d);
        return JsonValue.Create(v);
    }

    /// <summary>Parses Ossie YAML/JSON text into the typed document (no validation; see <see cref="OssieValidator"/>).</summary>
    public static OssieDocument ParseDocument(string text)
    {
        var node = ToJson(text);
        return FromJson(node);
    }

    public static OssieDocument FromJson(JsonNode? node)
    {
        if (node is not JsonObject) throw new OssieParseException("The document must be a mapping (an Ossie semantic model at the root).");
        try
        {
            return node.Deserialize<OssieDocument>(OssieSpec.Json) ?? throw new OssieParseException("The document is empty.");
        }
        catch (JsonException ex)
        {
            throw new OssieParseException("The document doesn't have the Ossie shape: " + ex.Message, null, null, ex);
        }
    }

    // ------------------------------------------------------------------ write

    /// <summary>Serializes the document as YAML in the spec's layout (keys in spec order, block style, indented lists).</summary>
    public static string ToYaml(OssieDocument doc) => ToYaml(JsonSerializer.SerializeToNode(doc, OssieSpec.Json));

    /// <summary>Lists of names that read better inline (<c>primary_key: [id]</c>).</summary>
    private static readonly HashSet<string> FlowKeys = new(StringComparer.Ordinal)
    {
        "primary_key", "unique_keys", "from_columns", "to_columns", "group_labels",
    };

    public static string ToYaml(JsonNode? node)
    {
        var sw = new StringWriter { NewLine = "\n" };
        var settings = new EmitterSettings(2, int.MaxValue, false, 1024, true, true);
        var emitter = new Emitter(sw, settings);
        emitter.Emit(new StreamStart());
        emitter.Emit(new DocumentStart());
        Emit(emitter, node, flow: false);
        emitter.Emit(new DocumentEnd(true));
        emitter.Emit(new StreamEnd());
        return sw.ToString();
    }

    private static void Emit(IEmitter e, JsonNode? node, bool flow)
    {
        switch (node)
        {
            case null:
                e.Emit(new Scalar(AnchorName.Empty, TagName.Empty, "null", ScalarStyle.Plain, true, false));
                break;
            case JsonObject obj:
                e.Emit(new MappingStart(AnchorName.Empty, TagName.Empty, true, flow ? MappingStyle.Flow : MappingStyle.Block));
                foreach (var (key, value) in obj)
                {
                    EmitString(e, key);
                    var childFlow = flow || (FlowKeys.Contains(key) && value is JsonArray a && IsShallow(a));
                    Emit(e, value, childFlow);
                }
                e.Emit(new MappingEnd());
                break;
            case JsonArray arr:
                e.Emit(new SequenceStart(AnchorName.Empty, TagName.Empty, true, flow ? SequenceStyle.Flow : SequenceStyle.Block));
                foreach (var item in arr) Emit(e, item, flow);
                e.Emit(new SequenceEnd());
                break;
            case JsonValue val:
                switch (val.GetValueKind())
                {
                    case JsonValueKind.String:
                        EmitString(e, val.GetValue<string>());
                        break;
                    case JsonValueKind.True:
                        e.Emit(new Scalar(AnchorName.Empty, TagName.Empty, "true", ScalarStyle.Plain, true, false));
                        break;
                    case JsonValueKind.False:
                        e.Emit(new Scalar(AnchorName.Empty, TagName.Empty, "false", ScalarStyle.Plain, true, false));
                        break;
                    case JsonValueKind.Number:
                        e.Emit(new Scalar(AnchorName.Empty, TagName.Empty, val.ToJsonString(), ScalarStyle.Plain, true, false));
                        break;
                    default:
                        e.Emit(new Scalar(AnchorName.Empty, TagName.Empty, "null", ScalarStyle.Plain, true, false));
                        break;
                }
                break;
        }
    }

    private static bool IsShallow(JsonArray a) =>
        a.All(x => x is JsonValue || (x is JsonArray inner && inner.All(y => y is JsonValue)));

    private static void EmitString(IEmitter e, string s)
    {
        ScalarStyle style;
        if (s.Contains('\n')) style = ScalarStyle.Literal;
        else if (NeedsQuotes(s)) style = ScalarStyle.DoubleQuoted;
        else style = ScalarStyle.Plain; // the emitter itself falls back to quotes when plain isn't allowed (": ", "#", leading "-", ...)
        e.Emit(new Scalar(AnchorName.Empty, TagName.Empty, s, style, style == ScalarStyle.Plain, style != ScalarStyle.Plain));
    }

    private static readonly Regex Ambiguous = new(
        @"^(y|Y|yes|Yes|YES|n|N|no|No|NO|true|True|TRUE|false|False|FALSE|on|On|ON|off|Off|OFF|null|Null|NULL|~)$" +
        @"|^[-+]?(\.[0-9_]+|[0-9][0-9_]*(\.[0-9_]*)?)([eE][-+]?[0-9]+)?$" +   // numbers (incl. YAML 1.1 underscores)
        @"|^[-+]?0[xob][0-9a-fA-F_]+$" +                                     // hex / octal / binary
        @"|^[-+]?\.(inf|Inf|INF|nan|NaN|NAN)$" +
        @"|^[-+]?[0-9][0-9_]*(:[0-5]?[0-9])+(\.[0-9_]*)?$" +                 // YAML 1.1 sexagesimal
        @"|^[0-9]{4}-[0-9]{1,2}-[0-9]{1,2}",                                 // dates / timestamps
        RegexOptions.Compiled);

    /// <summary>True when the text, written plain, would be read back as something other than this string.</summary>
    public static bool NeedsQuotes(string s) =>
        s.Length == 0 || char.IsWhiteSpace(s[0]) || char.IsWhiteSpace(s[^1]) || Ambiguous.IsMatch(s);
}
