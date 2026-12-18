using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Vault;

/// <summary>A refusal or bad request: the HTTP status, a stable reason and words a person or agent can act on.</summary>
public sealed record VaultProblem(int Status, string Reason, string Message);

/// <summary>A vault change whose audit row could not be written; the change was not kept.</summary>
public sealed class VaultNotRecordedException(Exception inner) : Exception("The vault change could not be recorded, so it was not made.", inner);

public sealed record VaultValue(string Name, int Version, string Value, DateTime GrantEndsAt);

/// <summary>
/// The credential vault: encryption, the run-time fetch and access requests. Permissions are read from the database on
/// every call, and no value leaves without its read being on record first.
/// </summary>
public sealed class VaultService
{
    public const string Kind = "secret";
    public const int MaxValueBytes = 16 * 1024, MaxText = 200, MaxHours = 24 * 365;
    /// <summary>The answer to every well-formed request, so it says nothing about which names exist.</summary>
    public const string RequestSent = "If there is a secret of that name, its owner will see your request. A request already waiting is not changed.";
    private static readonly Regex NameRule = new(@"^[a-z0-9._-]{1,80}\z", RegexOptions.CultureInvariant);

    private readonly AppDbContext _db;
    private readonly IDataProtectionProvider _protection;
    private readonly AccessEventLog _audit;
    private readonly ILogger<VaultService> _logger;

    public VaultService(AppDbContext db, IDataProtectionProvider protection, AccessEventLog audit, ILogger<VaultService> logger)
    {
        _db = db;
        _protection = protection;
        _audit = audit;
        _logger = logger;
    }

    public static bool IsName(string? name) => name != null && NameRule.IsMatch(name);
    public static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);
    public static bool IsSupport(ClaimsPrincipal user) => SupportAccessService.IsVisit(user) || user.FindFirst("principal_type")?.Value == "support";

    // bound to the row and its version: a ciphertext copied onto another secret does not decrypt
    private IDataProtector Protector(VaultSecretDb s) =>
        _protection.CreateProtector("ValuePulse.Vault.v1", s.CompanyId.ToString(), s.Id.ToString("N"), s.Version.ToString());

    public static string? ValueProblem(string? value) =>
        string.IsNullOrEmpty(value) ? "Enter the secret value."
        : Encoding.UTF8.GetByteCount(value) > MaxValueBytes ? "The value can be up to 16 KB." : null;

    /// <summary>Encrypts the value for the secret's current id and version.</summary>
    public void Seal(VaultSecretDb secret, string value) => secret.Ciphertext = Protector(secret).Protect(value);

    public Task RecordAsync(long companyId, Guid? secretId, long userId, string action, bool allowed, string? via,
        Guid? grantId = null, string? detail = null, CancellationToken ct = default) =>
        _audit.RecordNowAsync(companyId, Kind, secretId?.ToString() ?? "-", userId, action, allowed, via, grantId, detail, ct);

    /// <summary>
    /// Saves the pending vault change together with its audit row: both are kept or neither is. A failed audit write
    /// throws <see cref="VaultNotRecordedException"/>; a failed save throws as <see cref="DbContext.SaveChangesAsync(CancellationToken)"/> does.
    /// </summary>
    public async Task SaveRecordedAsync(long companyId, Guid secretId, long userId, string action, bool allowed, string? via,
        Guid? grantId, string? detail, CancellationToken ct)
    {
        async Task Record()
        {
            try { await RecordAsync(companyId, secretId, userId, action, allowed, via, grantId, detail, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { throw new VaultNotRecordedException(ex); }
        }

        if (_db.Database.IsRelational())
        {
            // one transaction: the audit insert is raw SQL on the same connection, so it commits or rolls back with the change
            await _db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var tx = await _db.Database.BeginTransactionAsync(ct);
                await _db.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct);
                await Record();
                await tx.CommitAsync(ct);
            });
            _db.ChangeTracker.AcceptAllChanges();
            return;
        }

        // databases without transactions (the in-memory one of tests): the saved change is undone when its record fails
        var undo = _db.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified)
            .Select(e => (Entry: e, e.State, Original: e.OriginalValues.Clone())).ToList();
        await _db.SaveChangesAsync(ct);
        try { await Record(); }
        catch (VaultNotRecordedException)
        {
            foreach (var (entry, state, original) in undo)
            {
                if (state == EntityState.Added) entry.State = EntityState.Deleted;
                else entry.CurrentValues.SetValues(original);
            }
            await _db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
    }

    /// <summary>The account if it may use the vault at all: this company's, active, not a provider support account.</summary>
    public async Task<UserDB?> ActiveAccountAsync(long companyId, long userId, CancellationToken ct) =>
        await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == companyId && u.Status == "active" && u.Kind != "support", ct);

    private static string RefusalMessage(string reason) => reason switch
    {
        "not_started" => "Your access has not started yet.",
        "expired" => "Your access has ended. Ask for access again.",
        "grant_revoked" => "Your access was revoked.",
        "secret_revoked" => "This secret was revoked.",
        "token_required" => "Values are only returned to an API token, never to a browser session.",
        _ => "You don't have access to this secret. You can ask for it with a purpose and a duration.",
    };

    public async Task<(VaultValue? Value, VaultProblem? Problem)> FetchAsync(long companyId, long userId, bool apiToken, bool support, string? name, CancellationToken ct)
    {
        var secret = IsName(name) ? await _db.VaultSecrets.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == companyId && s.Name == name, ct) : null;
        var grants = secret == null || support || await ActiveAccountAsync(companyId, userId, ct) == null
            ? new List<VaultGrantDb>()
            : await _db.VaultGrants.Where(g => g.CompanyId == companyId && g.SecretId == secret.Id && g.UserId == userId).ToListAsync(ct);
        var now = DateTime.UtcNow;
        var grant = grants.Where(g => g.RevokedAt == null && g.StartsAt <= now && g.EndsAt > now).OrderByDescending(g => g.EndsAt).FirstOrDefault();
        var latest = grant ?? grants.OrderByDescending(g => g.CreatedAt).FirstOrDefault();

        var reason = !apiToken ? "token_required"
            : latest == null ? "not_granted" // the same whether or not the name exists
            : secret!.RevokedAt != null ? "secret_revoked"
            : grant != null ? null
            : grants.Any(g => g.RevokedAt == null && g.StartsAt > now) ? "not_started"
            : latest.RevokedAt != null ? "grant_revoked" : "expired";

        string? value = null;
        if (reason == null)
        {
            try { value = Protector(secret!).Unprotect(secret!.Ciphertext!); }
            catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentNullException)
            {
                _logger.LogError("Vault secret {Secret} version {Version} could not be decrypted ({Error})", secret!.Id, secret.Version, ex.GetType().Name);
                reason = "unreadable";
            }
        }

        // a refusal names the secret only to the log of one the caller has had a grant on
        var on = latest == null ? null : secret;
        try
        {
            await RecordAsync(companyId, on?.Id, userId, "vault.fetch", reason == null, reason ?? "grant", latest?.Id,
                on == null ? null : $"v{on.Version} · {latest!.Purpose}", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Could not record a vault read; no value returned");
            return (null, new(503, "not_recorded", "The read could not be recorded, so no value was returned. Try again."));
        }

        if (reason == "unreadable") return (null, new(500, reason, "This secret can't be opened. Ask its owner to rotate it."));
        if (reason != null) return (null, new(403, reason, RefusalMessage(reason)));

        grant!.LastReadAt = now;
        grant.LastReadVersion = secret!.Version;
        await _db.SaveChangesAsync(ct);
        return (new VaultValue(secret.Name, secret.Version, value!, Utc(grant.EndsAt)), null);
    }

    /// <summary>Asks for access. The answer is the same whether or not a secret of that name exists.</summary>
    public async Task<VaultProblem?> RequestAsync(long companyId, long userId, bool support, string? name, string? purpose, int hours, CancellationToken ct)
    {
        purpose = purpose?.Trim() ?? "";
        if (!IsName(name)) return new(400, "invalid", "Give the secret's name: a-z, 0-9, dot, dash or underscore.");
        if (purpose.Length is 0 or > MaxText) return new(400, "invalid", "Say what it is for, in up to 200 characters.");
        if (hours is < 1 or > MaxHours) return new(400, "invalid", "Ask for 1 hour to 1 year.");
        if (support || await ActiveAccountAsync(companyId, userId, ct) == null) return new(403, "not_granted", "This account can't ask for secrets.");

        var secret = await _db.VaultSecrets.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == companyId && s.Name == name && s.RevokedAt == null, ct);
        if (secret == null) return null;
        // A waiting request is never changed: approval grants exactly what the owner was shown. A repeat is only logged.
        var waiting = await _db.VaultRequests.AnyAsync(r => r.SecretId == secret.Id && r.UserId == userId && r.Status == "pending", ct);
        if (!waiting)
        {
            _db.VaultRequests.Add(new VaultRequestDb
            {
                Id = Guid.NewGuid(), CompanyId = companyId, SecretId = secret.Id, UserId = userId,
                Purpose = purpose, Hours = hours, CreatedAt = DateTime.UtcNow,
            });
        }
        try
        {
            await SaveRecordedAsync(companyId, secret.Id, userId, "vault.request", !waiting, waiting ? "already_waiting" : "change", null, $"{hours}h · {purpose}", ct);
        }
        catch (VaultNotRecordedException ex)
        {
            _logger.LogError(ex.InnerException, "Could not record a vault access request; it was not filed");
            return new(503, "not_recorded", "The request could not be recorded, so it was not sent. Try again.");
        }
        return null;
    }

    /// <summary>What the caller has been granted and can still use: names and purpose, never values.</summary>
    public async Task<List<object>> MineAsync(long companyId, long userId, bool support, CancellationToken ct)
    {
        if (support || await ActiveAccountAsync(companyId, userId, ct) == null) return new();
        var now = DateTime.UtcNow;
        var rows = await (from g in _db.VaultGrants.AsNoTracking()
                          join s in _db.VaultSecrets.AsNoTracking() on g.SecretId equals s.Id
                          where g.CompanyId == companyId && s.CompanyId == companyId && g.UserId == userId
                                && g.RevokedAt == null && g.EndsAt > now && s.RevokedAt == null
                          orderby s.Name
                          select new { s.Name, s.Description, g.Purpose, g.StartsAt, g.EndsAt }).ToListAsync(ct);
        return rows.Select(r => (object)new { name = r.Name, description = r.Description, purpose = r.Purpose, startsAt = Utc(r.StartsAt), endsAt = Utc(r.EndsAt) }).ToList();
    }
}
