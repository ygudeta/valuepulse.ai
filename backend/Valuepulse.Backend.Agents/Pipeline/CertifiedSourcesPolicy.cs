using ValuePulse.Backend.Models.API.Products;

namespace Valuepulse.Backend.Agents.Pipeline
{
    /// <summary>
    /// "Certified sources only": the rules for what counts as certified and whether the mode applies to a chat.
    /// Pure functions so they are tested without a database. Everything unknown is uncertified (fail closed).
    /// </summary>
    public static class CertifiedSourcesPolicy
    {
        public const string Off = "off";
        public const string On = "on";
        /// <summary>The company lets each person turn the mode on or off per chat.</summary>
        public const string Choose = "choose";

        public const string RefusalHeadline = "I can't answer this from certified data.";
        public const string NotCertifiedLabel = "not certified, not used";
        public const string ReasoningLine = "Certified sources only: on";

        /// <summary>null/empty is a company that never set it (off); an unrecognised value is treated as on (fail closed).</summary>
        public static string NormalizeMode(string? mode)
        {
            if (string.IsNullOrWhiteSpace(mode)) return Off;
            return mode.Trim().ToLowerInvariant() switch
            {
                "off" => Off,
                "on" => On,
                "choose" => Choose,
                _ => On,
            };
        }

        public static bool IsValidMode(string? mode) =>
            mode != null && mode.Trim().ToLowerInvariant() is "off" or "on" or "choose";

        /// <summary>Company On forces it on, Off forces it off, "Let people choose" follows the chat's toggle.</summary>
        public static bool Effective(string? companyMode, bool? chatToggle) => NormalizeMode(companyMode) switch
        {
            On => true,
            Choose => chatToggle == true,
            _ => false,
        };

        /// <summary>A certified data product that is not archived. Anything else (draft, pending, unknown) is uncertified.</summary>
        public static bool IsCertifiedProduct(string? productStatus, string? certificationStatus) =>
            !string.Equals(productStatus, "archived", StringComparison.OrdinalIgnoreCase)
            && string.Equals(certificationStatus, "certified", StringComparison.OrdinalIgnoreCase);

        /// <summary>The Status in a product's CertificationJson ({"Status":"certified"} in either casing); null when unreadable.</summary>
        public static string? CertificationStatusOf(string? certificationJson)
        {
            if (string.IsNullOrWhiteSpace(certificationJson)) return null;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(certificationJson);
                if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (string.Equals(p.Name, "status", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                        return p.Value.GetString();
                return null;
            }
            catch (System.Text.Json.JsonException) { return null; }
        }

        /// <summary>A glossary whose current version carries a sign-off that is not stale.</summary>
        public static bool IsCertifiedGlossary(GlossaryGovernance? governance) =>
            governance?.Certified != null && governance.Certified.Stale != true;

        /// <summary>The same, from the stored GlossaryGovernanceJson; unreadable or missing is uncertified.</summary>
        public static bool IsCertifiedGlossaryJson(string? governanceJson)
        {
            if (string.IsNullOrWhiteSpace(governanceJson)) return false;
            try
            {
                return IsCertifiedGlossary(System.Text.Json.JsonSerializer.Deserialize<GlossaryGovernance>(governanceJson,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }));
            }
            catch (System.Text.Json.JsonException) { return false; }
        }

        /// <summary>
        /// A metric is certified when its formula is a certified KPI's, or it is a semantic measure the session marked
        /// "certified KPI". Metrics composed by AI, and semantic-layer-only measures, never are.
        /// </summary>
        public static bool IsCertifiedMetric(string? kind, bool formulaMatchesCertifiedKpi, string? businessSource)
        {
            if (string.Equals(kind, "composed", StringComparison.OrdinalIgnoreCase)) return false;
            if (formulaMatchesCertifiedKpi) return true;
            return string.Equals(kind, "semantic", StringComparison.OrdinalIgnoreCase)
                   && string.Equals(businessSource, "certified KPI", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The plain refusal: the headline, one line on why, and any uncertified product named as not used.</summary>
        public static string RefusalText(string reason, IEnumerable<string>? uncertifiedProducts = null)
        {
            var text = RefusalHeadline + " " + reason.Trim();
            var named = (uncertifiedProducts ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().Take(3).ToList();
            if (named.Count > 0) text += " " + string.Join(", ", named.Select(n => $"{n} ({NotCertifiedLabel})")) + ".";
            return text;
        }
    }
}
