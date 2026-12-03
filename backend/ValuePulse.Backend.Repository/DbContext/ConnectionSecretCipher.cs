using System.Text.Json;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Repository;

/// <summary>
/// Encrypts the secrets inside a connection's credentials (password, private keys, secret/account keys, tokens) where
/// they are stored: <c>Connections.Auth</c> (jsonb). The EF conversion seals on write and opens on read, so code that
/// works with <see cref="ConnectionFullAuth"/> always sees plain values and the database never holds them.
/// Sealed values look like <c>vpenc:v1:&lt;Data Protection payload&gt;</c>; plain values (rows written before this)
/// are still read and are sealed on the next save (Program.cs seals every row once at start-up).
/// The API sets <see cref="Protect"/> / <see cref="Unprotect"/> at start-up; without them (tools, design-time) values
/// pass through unchanged.
/// </summary>
public static class ConnectionSecretCipher
{
    public const string Prefix = "vpenc:v1:";

    public static Func<string, string>? Protect { get; set; }
    public static Func<string, string>? Unprotect { get; set; }
    /// <summary>Called when a sealed value can't be opened (other key ring or application name).</summary>
    public static Action<string>? Warn { get; set; }

    // credential fields that hold secrets; identifiers such as username, client_email or project_id stay readable
    private static readonly Regex Secret = new("(pass|pwd|secret|private|token|credential|key)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsSecretField(string name) =>
        Secret.IsMatch(name) && !name.Equals("username", StringComparison.OrdinalIgnoreCase);

    /// <summary>A copy of <paramref name="auth"/> with every secret sealed (the tracked object is not changed).</summary>
    public static ConnectionFullAuth? Seal(ConnectionFullAuth? auth) => Map(auth, SealValue);

    /// <summary>A copy of <paramref name="auth"/> with every sealed secret opened.</summary>
    public static ConnectionFullAuth? Open(ConnectionFullAuth? auth) => Map(auth, OpenValue);

    /// <summary>True when the stored credentials still hold a secret in plain text.</summary>
    public static bool HasPlainSecrets(ConnectionFullAuth? auth)
    {
        var c = auth?.Credentials;
        if (c == null || Protect == null) return false;
        if (!string.IsNullOrEmpty(c.Password) && !c.Password.StartsWith(Prefix)) return true;
        return c.ExtensionData?.Any(kv => IsSecretField(kv.Key) && kv.Value.ValueKind == JsonValueKind.String
                                          && kv.Value.GetString() is { Length: > 0 } s && !s.StartsWith(Prefix)) == true;
    }

    private static ConnectionFullAuth? Map(ConnectionFullAuth? auth, Func<string?, string?> f)
    {
        if (auth?.Credentials == null) return auth;
        var c = auth.Credentials;
        Dictionary<string, JsonElement>? ext = null;
        if (c.ExtensionData != null)
        {
            ext = new Dictionary<string, JsonElement>(c.ExtensionData.Count);
            foreach (var (k, v) in c.ExtensionData)
                ext[k] = IsSecretField(k) && v.ValueKind == JsonValueKind.String
                    ? JsonSerializer.SerializeToElement(f(v.GetString()))
                    : v;
        }
        return new ConnectionFullAuth
        {
            Method = auth.Method,
            Label = auth.Label,
            Credentials = new Credentials { Username = c.Username, Password = f(c.Password)!, ExtensionData = ext! },
        };
    }

    private static string? SealValue(string? v) =>
        string.IsNullOrEmpty(v) || v.StartsWith(Prefix) || Protect == null ? v : Prefix + Protect(v);

    private static string? OpenValue(string? v)
    {
        if (string.IsNullOrEmpty(v) || !v.StartsWith(Prefix) || Unprotect == null) return v;
        try { return Unprotect(v[Prefix.Length..]); }
        catch (Exception ex)
        {
            Warn?.Invoke($"a connection secret can't be decrypted ({ex.GetType().Name}); check the Data Protection key ring and DataProtection:ApplicationName");
            return v;
        }
    }
}
