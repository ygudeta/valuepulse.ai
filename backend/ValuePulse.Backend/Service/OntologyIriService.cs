using System;
using System.Collections.Generic;
using System.Linq;

namespace ValuePulse.Backend.API.Service
{
    public interface IOntologyIriService
    {
        string MintClassIri(string productId, string label);
        string MintPropertyIri(string productId, string verb);
        string MintAttributeIri(string productId, string classLabel, string attrName);
        string Slugify(string input);
    }

    public class OntologyIriService : IOntologyIriService
    {
        private const string BaseNamespace = "https://valuepulse.ai/ont";

        public string MintClassIri(string productId, string label)
            => $"{BaseNamespace}/{productId}/class/{ToPascalCase(label)}";

        public string MintPropertyIri(string productId, string verb)
            => $"{BaseNamespace}/{productId}/prop/{ToCamelCase(verb)}";

        public string MintAttributeIri(string productId, string classLabel, string attrName)
            => $"{BaseNamespace}/{productId}/attr/{ToPascalCase(classLabel)}.{ToCamelCase(attrName)}";

        public string Slugify(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "unnamed";
            return string.Concat(input.Split(new[] { ' ', '_', '-', '/', '.' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1).ToLowerInvariant()));
        }

        private static string ToPascalCase(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "Unnamed";
            var parts = input.Split(new[] { ' ', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Concat(parts.Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1).ToLowerInvariant()));
        }

        private static string ToCamelCase(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "unnamed";
            var pascal = ToPascalCase(input);
            return char.ToLowerInvariant(pascal[0]) + pascal.Substring(1);
        }
    }
}
