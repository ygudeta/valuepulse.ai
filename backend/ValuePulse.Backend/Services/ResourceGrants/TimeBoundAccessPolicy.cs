using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>Durations for one resource kind.</summary>
public sealed class TimeBoundAccessOptions
{
    /// <summary>Applied when a read-only grant is created without an expiry.</summary>
    public int DefaultReadDays { get; set; } = 30;
    /// <summary>Longest a read-only grant may last.</summary>
    public int MaxReadDays { get; set; } = 90;
    /// <summary>Applied when an elevated grant (edit, certify, manage access...) is created without an expiry.</summary>
    public int DefaultElevatedDays { get; set; } = 7;
    /// <summary>Longest an elevated grant may last.</summary>
    public int MaxElevatedDays { get; set; } = 14;
    /// <summary>A grant not used for this many days is reported as unused access.</summary>
    public int UnusedAfterDays { get; set; } = 30;
}

/// <summary>Configured under <c>AccessPolicy</c>: one block per resource kind.</summary>
public sealed class AccessPolicyOptions
{
    public TimeBoundAccessOptions DataProducts { get; set; } = new();

    /// <summary>
    /// Connections hold credentials and reach the whole source system (Databricks, Snowflake, Postgres...),
    /// so elevated access defaults shorter than for data products.
    /// </summary>
    public TimeBoundAccessOptions Connections { get; set; } = new() { DefaultElevatedDays = 3, MaxElevatedDays = 7 };
}

/// <summary>
/// Just-in-time access for data products (asset and 360) and connections: anyone who is not the resource's owner
/// (or, for products, a custodian) only gets time-limited access. Read-only grants default to 30 days (max 90);
/// elevated grants are shorter (products 7/14 days, connections 3/7 days). Grants whose principals are all
/// stewards of the resource may stay permanent. Other resource kinds are not time-bound.
/// </summary>
public sealed class TimeBoundAccessPolicy
{
    /// <summary>Product permission keys that only let someone look at or ask about a data product.</summary>
    public static readonly IReadOnlySet<string> ProductReadOnlyKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "productsList", "productDetailsRead", "productInsightsRead", "productSemanticsRead", "productAuditRead",
        "productAIChat", "productQuery", "productLineageRead", "productOntologyRead", "productGlossaryRead", "productRequest",
    };

    /// <summary>Connection permission keys that only let someone look at, browse or query through a connection.</summary>
    public static readonly IReadOnlySet<string> ConnectionReadOnlyKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "connectionsList", "connectionDetailsRead", "connectionRepositoryRead", "connectionAuditRead",
        "connectionLineageRead", "connectionQuery", "connectionAIChat",
    };

    public static bool IsTimeBound(string kind) => kind is ResourceGrantKinds.Product or ResourceGrantKinds.Connection;

    public static bool IsElevated(string kind, IEnumerable<string> permissionKeys)
    {
        var readOnly = kind == ResourceGrantKinds.Connection ? ConnectionReadOnlyKeys : ProductReadOnlyKeys;
        return permissionKeys.Any(k => !readOnly.Contains(k));
    }

    /// <summary>Data-product shorthand.</summary>
    public static bool IsElevated(IEnumerable<string> productPermissionKeys) => IsElevated(ResourceGrantKinds.Product, productPermissionKeys);

    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;
    public AccessPolicyOptions Options { get; }

    public TimeBoundAccessPolicy(AppDbContext db, ICurrentUserContext current, IOptions<AccessPolicyOptions> options)
    {
        _db = db;
        _current = current;
        Options = options.Value;
    }

    public TimeBoundAccessOptions For(string kind) => kind == ResourceGrantKinds.Connection ? Options.Connections : Options.DataProducts;

    private static string Noun(string kind) => kind == ResourceGrantKinds.Connection ? "a connection" : "a data product";

    /// <summary>
    /// Returns the expiry to store: the requested one when within policy, the default when none was given, or null
    /// (permanent) only for stewards. Throws <see cref="InvalidOperationException"/> (HTTP 400) with a plain
    /// explanation when the request breaks the policy. Kinds that aren't time-bound keep the requested value.
    /// </summary>
    public async Task<DateTime?> ResolveExpiryAsync(string kind, long resourceId, IReadOnlyCollection<string> permissionKeys,
        IReadOnlyCollection<(string Kind, long Id)> principals, DateTime? requested, CancellationToken ct)
    {
        if (!IsTimeBound(kind)) return requested;
        var now = DateTime.UtcNow;
        var opts = For(kind);
        var elevated = IsElevated(kind, permissionKeys);
        var maxDays = elevated ? opts.MaxElevatedDays : opts.MaxReadDays;
        var defaultDays = elevated ? opts.DefaultElevatedDays : opts.DefaultReadDays;
        var level = elevated ? "Elevated" : "Read-only";

        if (requested is DateTime r)
        {
            // A date without a time means "through that day".
            var end = r.TimeOfDay == TimeSpan.Zero ? r.Date.AddDays(1).AddSeconds(-1) : r;
            if (end <= now)
                throw new InvalidOperationException("The expiry date is in the past. Choose a future date.");
            if (end > now.AddDays(maxDays).AddDays(1) && !await AllStewardsAsync(kind, resourceId, principals, ct))
                throw new InvalidOperationException($"{level} access to {Noun(kind)} can last at most {maxDays} days. Choose an earlier expiry.");
            return end;
        }

        if (await AllStewardsAsync(kind, resourceId, principals, ct))
            return null; // the resource's own stewards may keep standing access

        return now.Date.AddDays(defaultDays + 1).AddSeconds(-1);
    }

    /// <summary>True when every principal is a user who owns (or, for products, is a custodian of) the resource.</summary>
    public async Task<bool> AllStewardsAsync(string kind, long resourceId, IReadOnlyCollection<(string Kind, long Id)> principals, CancellationToken ct)
    {
        if (principals.Count == 0 || principals.Any(p => p.Kind != "user")) return false;
        var stewards = await StewardIdsAsync(kind, resourceId, ct);
        return stewards.Count > 0 && principals.All(p => stewards.Contains(p.Id));
    }

    public async Task<HashSet<long>> StewardIdsAsync(string kind, long resourceId, CancellationToken ct)
    {
        var ids = new HashSet<long>();
        if (kind == ResourceGrantKinds.Product)
        {
            var product = await _db.Products.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == resourceId && p.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
            if (product == null) return ids;
            ids.Add(product.OwnerId);
            foreach (var c in product.Custodians ?? new())
                if (long.TryParse(c.Id, out var id)) ids.Add(id);
        }
        else if (kind == ResourceGrantKinds.Connection)
        {
            var owner = await _db.Connections.AsNoTracking()
                .Where(c => c.Id == resourceId && c.CompanyId == _current.CompanyId)
                .Select(c => c.OwnerId).FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (owner != null) ids.Add(owner.Value);
        }
        return ids;
    }
}
