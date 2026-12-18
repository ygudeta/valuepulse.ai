using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Auth;

/// <summary>
/// Integrations (service principals): CI jobs, scripts, MCP clients and connected apps that call the API without a
/// person. Each is an account of kind "service" in one company, with a role (and any grants) like a person, but it
/// never gets what the Everyone team gives people, can't sign in interactively, and authenticates with OAuth 2.0
/// client credentials at <c>/oauth/token</c>. Secrets are random, kept only as SHA-256, shown once, expire, and
/// revoking one ends the tokens issued with it on their next request.
/// </summary>
public sealed class ServicePrincipalService
{
    public const string SecretClaim = "sp_sid";
    public const string SecretPrefix = "vps_";
    private const int MaxFailuresPerWindow = 10;
    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(5);

    private readonly AppDbContext _db;
    private readonly IMemoryCache _cache;
    private readonly IAccessTokenIssuer _tokens;
    private readonly AccessEventLog _audit;

    public ServicePrincipalService(AppDbContext db, IMemoryCache cache, IAccessTokenIssuer tokens, AccessEventLog audit)
    {
        _db = db;
        _cache = cache;
        _tokens = tokens;
        _audit = audit;
    }

    public static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    public sealed record Created(UserDB User, ServicePrincipalDB Principal);

    public async Task<Created> CreateAsync(long companyId, string name, string? description, long roleId, long by)
    {
        var clientId = "vpc_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        var user = new UserDB
        {
            CompanyId = companyId,
            Name = name.Trim(),
            Email = $"{clientId}@service.valuepulse.invalid", // not a mailbox: no identity provider can ever present it
            Status = "active",
            RoleId = roleId,
            Kind = "service",
            OwnerId = by,
            CreatedDate = DateTime.UtcNow,
        };
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        var sp = new ServicePrincipalDB { UserId = user.Id, CompanyId = companyId, ClientId = clientId, Description = description?.Trim(), OwnerUserId = by, CreatedBy = by };
        _db.ServicePrincipals.Add(sp);
        await _db.SaveChangesAsync();
        await _audit.WriteAsync(companyId, "ServicePrincipal", user.Id.ToString(), by, "sp.create", true, "service", detail: $"{name} (role {roleId})", collapse: false);
        return new Created(user, sp);
    }

    public sealed record NewSecret(ServicePrincipalSecretDB Row, string Value);

    public async Task<NewSecret> AddSecretAsync(long userId, long companyId, string? label, int days, long by)
    {
        var value = SecretPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var row = new ServicePrincipalSecretDB
        {
            UserId = userId,
            CompanyId = companyId,
            Label = string.IsNullOrWhiteSpace(label) ? $"Secret {DateTime.UtcNow:yyyy-MM-dd}" : label.Trim(),
            Hash = Hash(value),
            Hint = value[^4..],
            CreatedBy = by,
            ExpiresAt = DateTime.UtcNow.AddDays(Math.Clamp(days, 1, 730)),
        };
        _db.ServicePrincipalSecrets.Add(row);
        await _db.SaveChangesAsync();
        await _audit.WriteAsync(companyId, "ServicePrincipal", userId.ToString(), by, "sp.secret.create", true, "service", detail: $"{row.Label}, expires {row.ExpiresAt:yyyy-MM-dd}", collapse: false);
        return new NewSecret(row, value);
    }

    public async Task<bool> RevokeSecretAsync(long userId, long companyId, Guid secretId, long by)
    {
        var row = await _db.ServicePrincipalSecrets.FirstOrDefaultAsync(s => s.Id == secretId && s.UserId == userId && s.CompanyId == companyId);
        if (row == null) return false;
        row.RevokedAt ??= DateTime.UtcNow;
        await _db.SaveChangesAsync();
        _cache.Remove(SecretKey(secretId.ToString()));
        await _audit.WriteAsync(companyId, "ServicePrincipal", userId.ToString(), by, "sp.secret.revoke", true, "service", detail: row.Label, collapse: false);
        return true;
    }

    /// <summary>Revokes all of an integration's secrets (when it is removed).</summary>
    public async Task RevokeAllAsync(long userId)
    {
        var rows = await _db.ServicePrincipalSecrets.Where(s => s.UserId == userId && s.RevokedAt == null).ToListAsync();
        foreach (var r in rows) { r.RevokedAt = DateTime.UtcNow; _cache.Remove(SecretKey(r.Id.ToString())); }
        await _db.SaveChangesAsync();
    }

    private static string SecretKey(string id) => $"sp:secret:{id}";

    /// <summary>Whether the secret a token was issued with is still live (cached 30 s; a revoke clears it at once).</summary>
    public async Task<bool> SecretStillValidAsync(string secretId, long userId)
    {
        if (!Guid.TryParse(secretId, out var id)) return false;
        if (_cache.TryGetValue(SecretKey(secretId), out bool ok)) return ok;
        var now = DateTime.UtcNow;
        ok = await _db.ServicePrincipalSecrets.AsNoTracking().AnyAsync(s => s.Id == id && s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now);
        _cache.Set(SecretKey(secretId), ok, TimeSpan.FromSeconds(30));
        return ok;
    }

    public sealed record TokenResult(string? AccessToken, int ExpiresIn, string? Error, string? ErrorDescription);

    /// <summary>OAuth 2.0 client credentials: a token for the integration, or invalid_client.</summary>
    public async Task<TokenResult> IssueAsync(string? clientId, string? clientSecret, string? ip)
    {
        clientId = clientId?.Trim();
        if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(clientSecret))
            return new TokenResult(null, 0, "invalid_request", "client_id and client_secret are required.");
        var failKey = $"sp:fail:{clientId}";
        var failures = _cache.TryGetValue(failKey, out int f) ? f : 0;
        if (failures >= MaxFailuresPerWindow)
            return new TokenResult(null, 0, "invalid_client", "Too many failed attempts. Try again in a few minutes.");

        var sp = await _db.ServicePrincipals.AsNoTracking().FirstOrDefaultAsync(p => p.ClientId == clientId);
        var hash = Hash(clientSecret);
        var now = DateTime.UtcNow;
        var secret = sp == null ? null : await _db.ServicePrincipalSecrets.FirstOrDefaultAsync(s => s.UserId == sp.UserId && s.Hash == hash);
        var user = sp == null ? null : await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == sp.UserId && u.Kind == "service");
        string? why = sp == null || secret == null ? "unknown client or wrong secret"
            : secret.RevokedAt != null ? "secret revoked"
            : secret.ExpiresAt <= now ? "secret expired"
            : user == null || !string.Equals(user.Status, "active", StringComparison.OrdinalIgnoreCase) ? "integration disabled"
            : await AgentRules.LacksResponsibleAsync(_db, user) ? "responsible person inactive"
            : null;
        if (why != null)
        {
            _cache.Set(failKey, failures + 1, FailureWindow);
            if (sp != null) await _audit.WriteAsync(sp.CompanyId, "ServicePrincipal", sp.UserId.ToString(), sp.UserId, "sp.token", false, why, detail: ip, collapse: true);
            // one answer for every failure: don't tell a caller which part was wrong
            return new TokenResult(null, 0, "invalid_client", "Client authentication failed.");
        }
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user!.RoleId && r.CompanyId == user.CompanyId);
        var (token, expires) = _tokens.CreateAccessToken(user!, role, new[] { new Claim(SecretClaim, secret!.Id.ToString()) });
        secret.LastUsedAt = now;
        var tracked = await _db.ServicePrincipals.FirstAsync(p => p.UserId == sp!.UserId);
        tracked.LastUsedAt = now;
        await _db.SaveChangesAsync();
        await _audit.WriteAsync(sp!.CompanyId, "ServicePrincipal", sp.UserId.ToString(), sp.UserId, "sp.token", true, "service", detail: ip, collapse: true);
        return new TokenResult(token, expires, null, null);
    }
}
