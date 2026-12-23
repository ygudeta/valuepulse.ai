using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Auth.Mfa;

/// <summary>
/// Second factor at sign-in. A browser session carries the claim <see cref="Claim"/> once the person entered an
/// authenticator code (or a recovery code), or once Microsoft says it already asked for MFA. The company policy
/// (Access management → Sign-in security) decides who must have one: off, admins, or everyone (default), with a grace
/// period for people who haven't set it up yet. Anyone who has set up an authenticator is always asked for it.
/// </summary>
public sealed class MfaService
{
    public const string Claim = "vp_mfa";
    public const int RecoveryCount = 10;
    private const int MaxFailures = 5;
    private static readonly TimeSpan Lock = TimeSpan.FromMinutes(5);

    private readonly AppDbContext _db;
    private readonly GovernanceSettingsService _settings;
    private readonly IDataProtector _protector;
    private readonly IMemoryCache _cache;
    private readonly AccessEventLog _audit;
    private readonly IConfiguration _cfg;
    private readonly ILogger<MfaService> _log;

    public MfaService(AppDbContext db, GovernanceSettingsService settings, IDataProtectionProvider protection, IMemoryCache cache, AccessEventLog audit, IConfiguration cfg, ILogger<MfaService> log)
    {
        _log = log;
        _db = db;
        _settings = settings;
        _protector = protection.CreateProtector("ValuePulse.Mfa.v1");
        _cache = cache;
        _audit = audit;
        _cfg = cfg;
    }

    public sealed record Enrolment(bool Confirmed, bool Pending, string Stamp, int RecoveryLeft, DateTime? ConfirmedAt, DateTime? LastUsedAt);

    public sealed record Status(string Policy, bool Required, bool Enrolled, bool Pending, bool Verified, string? Step, DateTime? GraceUntil, int RecoveryLeft, string? Method);

    private static string CacheKey(long userId) => $"mfa:{userId}";

    /// <summary>The person's authenticator state (cached 30 s; changes here clear it).</summary>
    public async Task<Enrolment?> EnrolmentAsync(long userId)
    {
        if (_cache.TryGetValue(CacheKey(userId), out Enrolment? hit)) return hit;
        var row = await _db.UserMfa.AsNoTracking().FirstOrDefaultAsync(r => r.UserId == userId);
        var e = row == null ? null : new Enrolment(row.ConfirmedAt != null, row.ConfirmedAt == null, row.Stamp, row.RecoveryHashes.Count, row.ConfirmedAt, row.LastUsedAt);
        _cache.Set(CacheKey(userId), e, TimeSpan.FromSeconds(30));
        return e;
    }

    private void Forget(long userId) => _cache.Remove(CacheKey(userId));

    public static bool IsAdmin(ClaimsPrincipal user) =>
        JwtScopeClaims.HasScope(user, "roles", "roleUpdate") || JwtScopeClaims.HasScope(user, "roles", "roleMemberCreate") ||
        JwtScopeClaims.HasScope(user, "users", "userUpdate") || JwtScopeClaims.HasScope(user, "roles", "roleCreate");

    /// <summary>Whether the session's MFA mark is still good: from Microsoft, or from the authenticator as it is now (a reset or re-enrolment voids it).</summary>
    public static bool MarkValid(string? mark, Enrolment? e)
    {
        if (string.IsNullOrEmpty(mark)) return false;
        var parts = mark.Split(':', 2);
        if (parts[0] == "idp") return true;
        return e is { Confirmed: true } && parts.Length == 2 && parts[1] == e.Stamp;
    }

    public async Task<Status> StatusAsync(ClaimsPrincipal user, long userId, long companyId)
    {
        var settings = await _settings.GetAsync(companyId);
        if (settings.MfaSince == null)
        {
            // stamping the start of the grace period is best effort: with the store unreadable nothing is written (it is retried next time)
            try { settings = await _settings.SaveMfaAsync(companyId, settings.MfaPolicy, settings.MfaGraceDays, "system"); }
            catch (GovernanceSettingsUnavailableException) { }
        }
        var e = await EnrolmentAsync(userId);
        var mark = user.FindFirst(Claim)?.Value;
        var verified = MarkValid(mark, e);
        var required = settings.MfaPolicy switch { "everyone" => true, "admins" => IsAdmin(user), _ => false };
        DateTime? graceUntil = null;
        string? step = null;
        if (!verified)
        {
            if (e is { Confirmed: true }) step = "verify";
            else if (required)
            {
                var joined = await _db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => (DateTime?)u.CreatedDate).FirstOrDefaultAsync() ?? DateTime.UtcNow;
                var start = new[] { settings.MfaSince ?? DateTime.UtcNow, DateTime.SpecifyKind(joined, DateTimeKind.Utc) }.Max();
                graceUntil = start.AddDays(settings.MfaGraceDays);
                if (DateTime.UtcNow >= graceUntil) step = "setup";
            }
        }
        return new Status(settings.MfaPolicy, required, e is { Confirmed: true }, e is { Pending: true }, verified, step, graceUntil, e?.RecoveryLeft ?? 0, mark?.Split(':')[0]);
    }

    public sealed record Setup(string Secret, string Uri, string Issuer, string Account);

    /// <summary>A new secret for the authenticator app (replaces an unfinished setup). Refused once one is confirmed.</summary>
    public async Task<Setup?> BeginAsync(long userId, long companyId, string email)
    {
        var row = await _db.UserMfa.FirstOrDefaultAsync(r => r.UserId == userId);
        if (row?.ConfirmedAt != null) return null;
        var secret = Totp.NewSecret();
        if (row == null) _db.UserMfa.Add(row = new UserMfaDB { UserId = userId, CompanyId = companyId });
        row.Secret = _protector.Protect(secret);
        row.CreatedAt = DateTime.UtcNow;
        row.LastStep = 0;
        row.Failures = 0;
        row.LockedUntil = null;
        row.RecoveryHashes = new();
        await _db.SaveChangesAsync();
        Forget(userId);
        var issuer = _cfg["Mfa:Issuer"] ?? "ValuePulse";
        var uri = $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(email)}?secret={secret}&issuer={Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits=6&period={Totp.Period}";
        return new Setup(secret, uri, issuer, email);
    }

    public enum CodeResult { Ok, Wrong, Locked, NotSetUp }

    private async Task<(CodeResult Result, UserMfaDB? Row)> CheckAsync(long userId, string code, bool wantConfirmed)
    {
        var row = await _db.UserMfa.FirstOrDefaultAsync(r => r.UserId == userId);
        if (row == null || (row.ConfirmedAt != null) != wantConfirmed) return (CodeResult.NotSetUp, row);
        if (row.LockedUntil > DateTime.UtcNow) return (CodeResult.Locked, row);
        string secret;
        try { secret = _protector.Unprotect(row.Secret); }
        catch (CryptographicException)
        {
            _log.LogWarning("MFA: the authenticator secret of user {UserId} can't be decrypted (different Data Protection keys or DataProtection:ApplicationName than where it was set up)", userId);
            return (CodeResult.NotSetUp, row);
        }
        var step = Totp.Match(secret, code, DateTimeOffset.UtcNow, row.LastStep);
        if (step == null)
        {
            await FailAsync(row);
            return (row.LockedUntil > DateTime.UtcNow ? CodeResult.Locked : CodeResult.Wrong, row);
        }
        row.LastStep = step.Value;
        row.Failures = 0;
        row.LockedUntil = null;
        row.LastUsedAt = DateTime.UtcNow;
        return (CodeResult.Ok, row);
    }

    private async Task FailAsync(UserMfaDB row)
    {
        row.Failures++;
        if (row.Failures >= MaxFailures)
        {
            row.Failures = 0;
            row.LockedUntil = DateTime.UtcNow.Add(Lock);
        }
        await _db.SaveChangesAsync();
    }

    /// <summary>Finishes setup with the first code; returns the recovery codes (shown once) and the session mark.</summary>
    public async Task<(CodeResult Result, List<string>? Codes, string? Mark)> ConfirmAsync(long userId, long companyId, string code)
    {
        var (result, row) = await CheckAsync(userId, code, wantConfirmed: false);
        if (result != CodeResult.Ok || row == null) return (result, null, null);
        row.ConfirmedAt = DateTime.UtcNow;
        row.Stamp = Guid.NewGuid().ToString("N");
        var codes = NewRecoveryCodes(row);
        await _db.SaveChangesAsync();
        Forget(userId);
        await _audit.WriteAsync(companyId, "User", userId.ToString(), userId, "mfa.enroll", true, "mfa", collapse: false);
        return (result, codes, $"totp:{row.Stamp}");
    }

    public async Task<(CodeResult Result, string? Mark)> VerifyAsync(long userId, long companyId, string code)
    {
        var (result, row) = await CheckAsync(userId, code, wantConfirmed: true);
        if (result == CodeResult.Ok) await _db.SaveChangesAsync();
        await _audit.WriteAsync(companyId, "User", userId.ToString(), userId, "mfa.verify", result == CodeResult.Ok, result == CodeResult.Ok ? "mfa" : result.ToString().ToLowerInvariant());
        return (result, result == CodeResult.Ok ? $"totp:{row!.Stamp}" : null);
    }

    /// <summary>Signs in with a one-time recovery code (it is used up).</summary>
    public async Task<(CodeResult Result, string? Mark, int Left)> RecoverAsync(long userId, long companyId, string code)
    {
        var row = await _db.UserMfa.FirstOrDefaultAsync(r => r.UserId == userId);
        if (row?.ConfirmedAt == null) return (CodeResult.NotSetUp, null, 0);
        if (row.LockedUntil > DateTime.UtcNow) return (CodeResult.Locked, null, row.RecoveryHashes.Count);
        var hash = Hash(code);
        if (!row.RecoveryHashes.Contains(hash))
        {
            await FailAsync(row);
            await _audit.WriteAsync(companyId, "User", userId.ToString(), userId, "mfa.recovery", false, "wrong");
            return (row.LockedUntil > DateTime.UtcNow ? CodeResult.Locked : CodeResult.Wrong, null, row.RecoveryHashes.Count);
        }
        row.RecoveryHashes = row.RecoveryHashes.Where(h => h != hash).ToList();
        row.Failures = 0;
        row.LastUsedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        Forget(userId);
        await _audit.WriteAsync(companyId, "User", userId.ToString(), userId, "mfa.recovery", true, "mfa", detail: $"{row.RecoveryHashes.Count} left", collapse: false);
        return (CodeResult.Ok, $"recovery:{row.Stamp}", row.RecoveryHashes.Count);
    }

    public async Task<List<string>?> RegenerateRecoveryAsync(long userId, long companyId)
    {
        var row = await _db.UserMfa.FirstOrDefaultAsync(r => r.UserId == userId);
        if (row?.ConfirmedAt == null) return null;
        var codes = NewRecoveryCodes(row);
        await _db.SaveChangesAsync();
        Forget(userId);
        await _audit.WriteAsync(companyId, "User", userId.ToString(), userId, "mfa.recovery.regenerate", true, "mfa", collapse: false);
        return codes;
    }

    /// <summary>Removes a person's authenticator: by themselves with a current code (to move to a new phone), or by an admin.</summary>
    public async Task<CodeResult> RemoveAsync(long userId, long companyId, long byUserId, string? code)
    {
        if (code != null)
        {
            var (result, _) = await CheckAsync(userId, code, wantConfirmed: true);
            if (result != CodeResult.Ok) return result;
        }
        var row = await _db.UserMfa.FirstOrDefaultAsync(r => r.UserId == userId && r.CompanyId == companyId);
        if (row == null) return CodeResult.NotSetUp;
        _db.UserMfa.Remove(row);
        await _db.SaveChangesAsync();
        Forget(userId);
        await _audit.WriteAsync(companyId, "User", userId.ToString(), byUserId, byUserId == userId ? "mfa.remove" : "mfa.reset", true, "mfa",
            detail: byUserId == userId ? null : $"reset by user {byUserId}", collapse: false);
        return CodeResult.Ok;
    }

    private static List<string> NewRecoveryCodes(UserMfaDB row)
    {
        const string chars = "abcdefghjkmnpqrstuvwxyz23456789";
        var codes = Enumerable.Range(0, RecoveryCount)
            .Select(_ => new string(Enumerable.Range(0, 10).Select(_ => chars[RandomNumberGenerator.GetInt32(chars.Length)]).ToArray()))
            .Select(c => $"{c[..5]}-{c[5..]}")
            .ToList();
        row.RecoveryHashes = codes.Select(Hash).ToList();
        return codes;
    }

    private static string Hash(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(new string((code ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()))));
}
