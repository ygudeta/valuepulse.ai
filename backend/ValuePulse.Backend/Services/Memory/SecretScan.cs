using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Services.Memory;

/// <summary>Finds recognisable secrets, so a note that holds one is refused instead of stored.</summary>
public static class SecretScan
{
    private static Regex Rx(string p) => new(p, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    private static readonly (Regex Pattern, string What)[] Kinds =
    {
        (Rx(@"-----BEGIN [A-Z ]*PRIVATE KEY"), "a private key block"),
        (Rx(@"\beyJ[\w-]{8,}\.[\w-]{8,}\.[\w-]+"), "an access token"),
        (Rx(@"\b(?:sk-[\w-]{16,}|gh[pousr]_\w{16,}|github_pat_\w{16,}|AKIA[0-9A-Z]{16}|xox[abprs]-[\w-]{10,}|dapi[0-9a-f]{16,}|AIza[\w-]{20,}|glpat-[\w-]{16,})"), "an access token"),
        (Rx(@"(?i)\bbearer\s+[\w.~+/=-]{20,}"), "an access token"),
        (Rx(@"://[^/\s:@""']+:[^/\s@""']+@"), "a password inside an address"),
        // No word boundary before the key word, so DB_PASSWORD and dbPassword count; a quote may close a JSON or YAML key.
        (Rx(@"(?i)(?:password|passwd|client_?secret|secret_?access_?key|secret_?key|api_?key|access_?token)[""']?\s*[=:]\s*[""']?[^\s""'<>\[\]{}]{8,}"), "a password or key"),
    };

    /// <summary>What kind of secret the texts hold, or null.</summary>
    public static string? Find(params string?[] texts)
    {
        foreach (var t in texts)
            if (!string.IsNullOrEmpty(t))
                foreach (var (pattern, what) in Kinds)
                    if (pattern.IsMatch(t)) return what;
        return null;
    }
}
