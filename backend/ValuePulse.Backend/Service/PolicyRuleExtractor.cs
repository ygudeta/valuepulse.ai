using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.DecisionIq;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Semantic;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Service
{
    public sealed class PolicyExtractRequest
    {
        /// <summary>A WorkIQ file (PDF, Word, text) ...</summary>
        [JsonPropertyName("workiqFileId")] public Guid? WorkIqFileId { get; set; }
        /// <summary>... or an uploaded file: its name and base64 content.</summary>
        [JsonPropertyName("fileName")] public string? FileName { get; set; }
        [JsonPropertyName("content")] public string? ContentBase64 { get; set; }
    }

    public sealed class PolicyExtractResult
    {
        [JsonPropertyName("document")] public string Document { get; set; } = "";
        [JsonPropertyName("characters")] public int Characters { get; set; }
        [JsonPropertyName("summary")] public string? Summary { get; set; }
        [JsonPropertyName("rules")] public List<OntologyRuleDto> Rules { get; set; } = new();
        /// <summary>Per rule id: the sentence of the document it comes from, and whether that sentence was found verbatim.</summary>
        [JsonPropertyName("evidence")] public Dictionary<string, PolicyEvidence> Evidence { get; set; } = new();
        [JsonPropertyName("skipped")] public List<string> Skipped { get; set; } = new();
    }

    public sealed class PolicyEvidence
    {
        [JsonPropertyName("quote")] public string Quote { get; set; } = "";
        [JsonPropertyName("section")] public string? Section { get; set; }
        [JsonPropertyName("verified")] public bool Verified { get; set; }
    }

    /// <summary>
    /// Reads a company policy document (PDF, Word, text; from WorkIQ or uploaded) and drafts decision rules from it: only
    /// rule shapes DecisionIQ enforces, only entities of this ontology, each with the sentence it comes from. Nothing is
    /// saved: the rules come back as suggestions for a person to check, then save and certify.
    /// </summary>
    public sealed class PolicyRuleExtractor
    {
        private const int MaxChars = 60000;
        private readonly ArangoGraphService _arango;
        private readonly WorkIqService _workIq;
        private readonly OpenAIService _ai;
        private readonly DecisionIqClient _diq;
        private readonly ICurrentUserContext _user;
        private readonly ILogger<PolicyRuleExtractor> _logger;

        public PolicyRuleExtractor(ArangoGraphService arango, WorkIqService workIq, OpenAIService ai, DecisionIqClient diq, ICurrentUserContext user, ILogger<PolicyRuleExtractor> logger)
        {
            _arango = arango; _workIq = workIq; _ai = ai; _diq = diq; _user = user; _logger = logger;
        }

        public async Task<PolicyExtractResult> ExtractAsync(long productId, PolicyExtractRequest req, CancellationToken ct)
        {
            var (name, text) = await ReadTextAsync(req, ct);
            if (string.IsNullOrWhiteSpace(text))
                throw new OntologyEditException(StatusCodes.Status422UnprocessableEntity, $"No text could be read from {name}. Use a PDF with selectable text, a Word (.docx) or a text file.");
            var ontology = await _arango.GetOntologyByProductIdAsync(productId.ToString())
                           ?? throw new OntologyEditException(StatusCodes.Status404NotFound, "This product has no ontology yet.");
            var catalog = await _diq.GetRuleCatalogAsync(ct);
            var kinds = catalog.GetProperty("kinds");
            var entities = ontology.Content.Entities ?? new();
            var existing = (ontology.Content.Rules ?? new()).Select(r => r.Name).ToList();
            var body = text.Length > MaxChars ? text[..MaxChars] : text;

            var sb = new StringBuilder();
            sb.AppendLine("You extract operating rules from a company policy document so an optimizer can enforce them when it builds plans (rosters, crew duties, shipments).");
            sb.AppendLine("Return ONLY rules the document states as a measurable limit or requirement. Never invent values. Skip pay, benefits and conduct rules that are not limits on a plan.");
            sb.AppendLine("\n### Rule kinds (use exactly one of these ids; params are what each needs):");
            foreach (var k in kinds.EnumerateObject())
                sb.AppendLine($"- {k.Name}: {k.Value.GetProperty("label").GetString()}. {k.Value.GetProperty("description").GetString()}");
            sb.AppendLine("\n### Entities of the business ontology (appliesTo must be one of these names; conditions use their attributes):");
            foreach (var e in entities)
                sb.AppendLine($"- {e.Name}: {string.Join(", ", (e.KeyAttributes ?? new()).Select(a => a.Name))}");
            if (existing.Count > 0) sb.AppendLine($"\n### Rules that already exist (do not repeat): {string.Join("; ", existing)}");
            sb.AppendLine(@"
### Output JSON
{""summary"": ""one sentence: what the document governs"",
 ""rules"": [{""name"": ""short rule name"", ""kind"": ""<kind id>"", ""appliesTo"": ""<entity name>"",
   ""limit"": number, ""unit"": ""h|days|tasks|%"", ""windowHours"": number|null, ""measure"": ""work|duty""|null,
   ""severity"": ""hard|soft"", ""penalty"": number|null,
   ""conditions"": [{""attribute"": ""<attribute of appliesTo>"", ""op"": ""=|!=|>|>=|<|<=|in"", ""value"": ""...""}],
   ""quote"": ""the exact sentence from the document"", ""section"": ""section or heading it is under""}]}
- windowHours: a week = 168, 7 days = 168, 28 days = 672. Hours stay hours; days per week use kind max_duties_in_window with unit days.
- severity soft only when the document allows exceptions with a cost; then penalty is that cost per unit over the limit.
- conditions only when the rule is limited to some people/records (for example a role or location).");
            sb.AppendLine($"\n### Document: {name}\n\"\"\"\n{body}\n\"\"\"");

            var ctx = new AiModelRequestContext
            {
                CompanyId = _user.CompanyId, UserId = _user.UserId, ComponentId = "ontology-agent", ComponentName = "Ontology Agent", TierKey = "tier1", MaxTokens = 4000,
            };
            var raw = await _ai.GetChatCompletionAsync(sb.ToString(), ctx, ct);
            var json = Regex.Match(raw ?? "", @"\{[\s\S]*\}").Value;
            JsonNode? root;
            try { root = JsonNode.Parse(json); }
            catch (JsonException) { throw new OntologyEditException(StatusCodes.Status502BadGateway, "The AI model's answer could not be read. Try again."); }

            var result = new PolicyExtractResult { Document = name, Characters = text.Length, Summary = root?["summary"]?.GetValue<string>() };
            var norm = Normalize(text);
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in root?["rules"]?.AsArray() ?? new JsonArray())
            {
                if (r == null) continue;
                string? S(string k) => r[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
                double? D(string k) => r[k] is JsonValue v && v.TryGetValue<double>(out var d) ? d : (double.TryParse(S(k), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : null);
                var rname = S("name") ?? "Rule";
                var kind = S("kind") ?? "";
                if (!kinds.TryGetProperty(kind, out _)) { result.Skipped.Add($"{rname}: kind \"{kind}\" is not one DecisionIQ enforces"); continue; }
                var target = entities.FirstOrDefault(e => string.Equals(e.Name, S("appliesTo"), StringComparison.OrdinalIgnoreCase));
                if (target == null) { result.Skipped.Add($"{rname}: \"{S("appliesTo")}\" is not an entity of this ontology"); continue; }
                var limit = D("limit");
                if (limit == null && kind != "qualification") { result.Skipped.Add($"{rname}: no numeric limit"); continue; }
                var p = new JsonObject();
                if (limit != null) p["limit"] = limit;
                if (S("unit") is { } unit) p["unit"] = unit;
                if (D("windowHours") is { } w) p["windowHours"] = w;
                if (S("measure") is { } m) p["measure"] = m;
                var conds = new JsonArray();
                foreach (var c in r["conditions"]?.AsArray() ?? new JsonArray())
                {
                    var an = c?["attribute"]?.GetValue<string>();
                    var attr = (target.KeyAttributes ?? new()).FirstOrDefault(a => string.Equals(a.Name, an, StringComparison.OrdinalIgnoreCase));
                    if (attr == null || c?["value"] == null) continue;
                    conds.Add(new JsonObject { ["attribute"] = attr.Name, ["op"] = c["op"]?.GetValue<string>() ?? "=", ["value"] = c["value"]!.ToString() });
                }
                if (conds.Count > 0) p["when"] = conds;
                var severity = S("severity") == "soft" ? "soft" : "hard";
                var id = "doc." + Regex.Replace(rname.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
                for (var i = 2; !used.Add(id); i++) id = $"{id}-{i}";
                var quote = S("quote") ?? "";
                var section = S("section");
                result.Rules.Add(new OntologyRuleDto
                {
                    Id = id, Name = rname, Kind = kind, AppliesTo = target.Id, Severity = severity,
                    Penalty = severity == "soft" ? D("penalty") ?? 0 : null, Enabled = true, Pack = "document",
                    Citation = string.IsNullOrWhiteSpace(section) ? name : $"{name} · {section}",
                    Description = string.IsNullOrWhiteSpace(quote) ? null : $"“{quote.Trim()}”",
                    Params = JsonDocument.Parse(p.ToJsonString()).RootElement.Clone(),
                });
                result.Evidence[id] = new PolicyEvidence { Quote = quote, Section = section, Verified = quote.Length > 0 && norm.Contains(Normalize(quote)) };
            }
            _logger.LogInformation("Policy document {Name} ({Chars} chars) gave {Rules} rule(s) for product {ProductId}; {Skipped} skipped.", LogSafe.Clean(name), text.Length, result.Rules.Count, productId, result.Skipped.Count);
            return result;
        }

        private static string Normalize(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9%]+", " ").Trim();

        private async Task<(string Name, string Text)> ReadTextAsync(PolicyExtractRequest req, CancellationToken ct)
        {
            if (req.WorkIqFileId is { } fid)
            {
                var (stream, name, type) = await _workIq.ReadAsync(_user.CompanyId, _user.UserId, fid, ct);
                await using var _ = stream;
                var ms = new MemoryStream();
                await stream.CopyToAsync(ms, ct);
                ms.Position = 0;
                return (name, TextOf(WithExtension(name, type), ms));
            }
            if (string.IsNullOrWhiteSpace(req.ContentBase64) || string.IsNullOrWhiteSpace(req.FileName))
                throw new OntologyEditException(StatusCodes.Status400BadRequest, "Choose a policy document (from WorkIQ or a PDF / Word file).");
            byte[] bytes;
            try { bytes = Convert.FromBase64String(req.ContentBase64); }
            catch (FormatException) { throw new OntologyEditException(StatusCodes.Status400BadRequest, "The file could not be read."); }
            if (bytes.Length > 25 * 1024 * 1024) throw new OntologyEditException(StatusCodes.Status413PayloadTooLarge, "The document is larger than 25 MB.");
            return (req.FileName, TextOf(req.FileName, new MemoryStream(bytes)));
        }

        private static string WithExtension(string name, string contentType)
        {
            if (Path.HasExtension(name)) return name;
            return name + (contentType switch
            {
                "application/pdf" => ".pdf",
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document" => ".docx",
                "text/markdown" => ".md",
                _ when contentType.StartsWith("text/") => ".txt",
                _ => "",
            });
        }

        private static string TextOf(string name, Stream s)
        {
            var ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext == ".doc")
                throw new OntologyEditException(StatusCodes.Status415UnsupportedMediaType, "Old Word (.doc) files can't be read. Save it as .docx or PDF and try again.");
            if (ext is ".html" or ".htm")
            {
                using var r = new StreamReader(s);
                return Regex.Replace(Regex.Replace(r.ReadToEnd(), "<[^>]+>", " "), @"\s+", " ");
            }
            return WorkIqIndexer.Extract(name, s, full: true);
        }
    }
}
