using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Auth;

public sealed class ExternalAccountLinker : IExternalAccountLinker
{
    private readonly AppDbContext _db;
    private readonly AuthProvisioningOptions _provisioning;
    private readonly ValuePulse.Backend.API.Services.ResourceGrants.GovernanceSettingsService? _settings;
    private readonly ValuePulse.Backend.API.Services.EntraId.EntraDirectorySync? _directory;
    private readonly ValuePulse.Backend.API.Services.EntraId.GoogleWorkspaceSync? _google;

    public ExternalAccountLinker(AppDbContext db, IOptions<AuthProvisioningOptions> provisioning,
        ValuePulse.Backend.API.Services.ResourceGrants.GovernanceSettingsService? settings = null,
        ValuePulse.Backend.API.Services.EntraId.EntraDirectorySync? directory = null,
        ValuePulse.Backend.API.Services.EntraId.GoogleWorkspaceSync? google = null)
    {
        _db = db;
        _provisioning = provisioning.Value;
        _settings = settings;
        _directory = directory;
        _google = google;
    }

    public async Task<LinkedUserResult> LinkOrGetUserAsync(
        string provider,
        string providerKey,
        string email,
        string? name,
        string? picture,
        CancellationToken cancellationToken = default,
        IdpFacts? facts = null)
    {
        facts ??= new IdpFacts();
        if (string.IsNullOrWhiteSpace(provider))
            throw new ArgumentException("Provider is required.", nameof(provider));
        if (string.IsNullOrWhiteSpace(providerKey))
            throw new ArgumentException("Provider key is required.", nameof(providerKey));
        if (string.IsNullOrWhiteSpace(email))
            throw new UnauthorizedAccessException("A verified email is required to sign in.");

        var emailNormalized = email.Trim().ToLowerInvariant();

        var isMicrosoft = string.Equals(provider, AuthProviders.Microsoft, StringComparison.OrdinalIgnoreCase);
        var tenant = facts.TenantId?.Trim().ToLowerInvariant();
        // An Entra object id is unique only within its tenant: Microsoft accounts are keyed by tenant + object id.
        var key = isMicrosoft && !string.IsNullOrEmpty(tenant) && !providerKey.Contains(':') ? $"{tenant}:{providerKey}" : providerKey;

        var existingLink = await _db.UserExternalLogins
            .Include(x => x.User!)
            .ThenInclude(u => u.Role)
            .FirstOrDefaultAsync(x => x.Provider == provider && x.ProviderKey == key, cancellationToken);
        if (existingLink == null && key != providerKey)
        {
            // a link made before keys carried the tenant: object ids are random GUIDs, so this is the same person; upgrade it
            existingLink = await _db.UserExternalLogins.Include(x => x.User!).ThenInclude(u => u.Role)
                .FirstOrDefaultAsync(x => x.Provider == provider && x.ProviderKey == providerKey, cancellationToken);
            if (existingLink != null)
            {
                existingLink.ProviderKey = key;
                await _db.SaveChangesAsync(cancellationToken);
            }
        }

        UserDB user;

        if (existingLink?.User != null)
        {
            user = existingLink.User;
        }
        else
        {
            user = await _db.Users
                .Include(u => u.Role)
                .FirstOrDefaultAsync(u => u.Email.ToLower() == emailNormalized, cancellationToken);

            // Claiming an existing account by email: the provider must vouch for that email for this company.
            // Microsoft's email/UPN is set by whoever runs the tenant, so only a tenant the account's company registered counts.
            if (user != null && !await MayClaimByEmailAsync(user, provider, tenant, facts))
                throw new UnauthorizedAccessException(isMicrosoft
                    ? "This Microsoft organization isn't connected to your ValuePulse company. Ask your administrator to add it under Access Management → Sign-in security, or sign in the way you did before."
                    : "This sign-in can't be matched to your ValuePulse account. Sign in the way you did before, or ask your administrator.");

            if (user is null && IsBootstrapSuperadmin(provider, emailNormalized) && facts.EmailVerified != false)
                user = await BootstrapSuperadminAsync(email, name, picture, cancellationToken);

            // joining a company that registered this tenant / Workspace domain and allows people to join on their own
            if (user is null)
                user = await AutoJoinAsync(provider, tenant, facts, email, name, picture, cancellationToken, oid: providerKey.Contains(':') ? providerKey.Split(':', 2)[1] : providerKey);

            if (user is null && _provisioning.AutoProvisionUsers && !isMicrosoft && facts.EmailVerified != false)
            {
                if (_provisioning.DefaultCompanyId is null)
                    throw new InvalidOperationException(
                        "Authentication:Provisioning:AutoProvisionUsers is enabled but DefaultCompanyId is not set.");

                var companyId = _provisioning.DefaultCompanyId.Value;
                if (!await _db.Companies.AsNoTracking().AnyAsync(c => c.Id == companyId, cancellationToken))
                    throw new InvalidOperationException(
                        $"Authentication:Provisioning:DefaultCompanyId {companyId} does not exist in the database.");

                user = await CreateUserAsync(companyId, await ResolveProvisionRoleIdAsync(companyId, cancellationToken), email, name, picture, cancellationToken);
            }

            if (user is null)
                throw new UnauthorizedAccessException(
                    "No ValuePulse user is linked to this account. Ask an administrator to create your account or link your email.");

            _db.UserExternalLogins.Add(new UserExternalLoginDB
            {
                UserId = user.Id,
                Provider = provider,
                ProviderKey = key,
                CreatedDate = DateTime.UtcNow,
            });
            await _db.SaveChangesAsync(cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(picture) && user.Image != picture)
        {
            user.Image = picture;
            await _db.SaveChangesAsync(cancellationToken);
        }

        // automatic identity management: a connected Entra directory refuses disabled accounts and keeps the
        // person's team memberships from linked groups current (this may also bring back an account it deactivated)
        if (isMicrosoft && _directory != null && !string.IsNullOrEmpty(tenant))
        {
            var check = await _directory.OnMicrosoftSignInAsync(user, tenant, key.Contains(':') ? key.Split(':', 2)[1] : providerKey, cancellationToken);
            if (check.Blocked) throw new UnauthorizedAccessException(check.Message ?? "This account is not allowed to sign in.");
        }
        // the same for a connected Google Workspace (only sign-ins from a Workspace domain are checked)
        if (string.Equals(provider, AuthProviders.Google, StringComparison.OrdinalIgnoreCase) && _google != null && !string.IsNullOrEmpty(facts.GoogleDomain))
        {
            var check = await _google.OnGoogleSignInAsync(user, providerKey, facts.GoogleDomain, cancellationToken);
            if (check.Blocked) throw new UnauthorizedAccessException(check.Message ?? "This account is not allowed to sign in.");
        }

        if (IsBlockedStatus(user.Status))
            throw new UnauthorizedAccessException("This account is not allowed to sign in.");

        var role = user.Role ?? await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user.RoleId, cancellationToken);
        return new LinkedUserResult { User = user, Role = role };
    }


    /// <summary>Whether this sign-in may claim <paramref name="user"/>'s account by email.</summary>
    private async Task<bool> MayClaimByEmailAsync(UserDB user, string provider, string? tenant, IdpFacts facts)
    {
        if (string.Equals(provider, AuthProviders.Microsoft, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(tenant) || _settings == null) return false;
            var s = await _settings.GetAsync(user.CompanyId);
            return s.EntraTenantIds.Contains(tenant);
        }
        // Google and GitHub verify the email themselves; refuse only when they say it isn't verified
        return facts.EmailVerified != false;
    }

    private async Task<UserDB?> AutoJoinAsync(string provider, string? tenant, IdpFacts facts, string email, string? name, string? picture, CancellationToken ct, string? oid = null)
    {
        if (_settings == null) return null;
        ValuePulse.Backend.API.Services.ResourceGrants.GovernanceSettingsDoc? owner = null;
        if (string.Equals(provider, AuthProviders.Microsoft, StringComparison.OrdinalIgnoreCase))
            owner = await _settings.OwnerOfAsync(tenant, null);
        else if (string.Equals(provider, AuthProviders.Google, StringComparison.OrdinalIgnoreCase)
                 && facts.EmailVerified == true && !string.IsNullOrWhiteSpace(facts.GoogleDomain)
                 && email.EndsWith("@" + facts.GoogleDomain, StringComparison.OrdinalIgnoreCase))
            owner = await _settings.OwnerOfAsync(null, facts.GoogleDomain);
        if (owner == null || owner.CompanyId <= 0) return null;
        // without auto-join, people in a group linked to one of the company's teams still join (just-in-time, as with
        // Databricks' automatic identity management): the directory says they belong
        var isGoogle = string.Equals(provider, AuthProviders.Google, StringComparison.OrdinalIgnoreCase);
        if (!owner.AutoJoin
            && !(!isGoogle && _directory != null && !string.IsNullOrEmpty(tenant) && !string.IsNullOrEmpty(oid)
                 && await _directory.InLinkedGroupAsync(owner.CompanyId, tenant, oid, ct))
            && !(isGoogle && _google != null && !string.IsNullOrEmpty(oid) && await _google.InLinkedGroupAsync(owner.CompanyId, oid, ct)))
            return null;
        return await CreateUserAsync(owner.CompanyId, await ResolveProvisionRoleIdAsync(owner.CompanyId, ct, forceNewMember: true), email, name, picture, ct);
    }

    private async Task<UserDB> CreateUserAsync(long companyId, long roleId, string email, string? name, string? picture, CancellationToken ct)
    {
        var user = new UserDB
        {
            CompanyId = companyId,
            Name = string.IsNullOrWhiteSpace(name) ? email.Split('@')[0] : name!,
            Email = email,
            Image = picture,
            Status = "active",
            RoleId = roleId,
            CreatedDate = DateTime.UtcNow,
        };
        _db.Users.Add(user);
        await _db.SaveChangesAsync(ct);
        await _db.Entry(user).Reference(u => u.Role).LoadAsync(ct);
        return user;
    }

    /// <summary>
    /// Uses configured <see cref="AuthProvisioningOptions.DefaultRoleId"/> when it exists in <c>Roles</c>;
    /// otherwise resolves by <see cref="AuthProvisioningOptions.DefaultProvisionRoleName"/> (default Admin) within the company, then globally.
    /// </summary>
    private async Task<long> ResolveProvisionRoleIdAsync(long companyId, CancellationToken cancellationToken, bool forceNewMember = false)
    {
        var configured = _provisioning.DefaultRoleId;
        // a configured role id only counts in its own company (it used to accept any company's role)
        if (!forceNewMember && configured is long cfg && cfg > 0 && await _db.Roles.AsNoTracking().AnyAsync(r => r.Id == cfg && r.CompanyId == companyId, cancellationToken))
            return cfg;

        // an explicitly configured role name, in this company only
        if (!forceNewMember && !string.IsNullOrWhiteSpace(_provisioning.DefaultProvisionRoleName))
        {
            var wanted = _provisioning.DefaultProvisionRoleName.Trim().ToLowerInvariant();
            var named = await _db.Roles.AsNoTracking()
                .Where(r => r.CompanyId == companyId && r.Name != null && r.Name.ToLower() == wanted)
                .OrderBy(r => r.Id).FirstOrDefaultAsync(cancellationToken);
            if (named != null) return named.Id;
        }

        return await NewMemberRoleIdAsync(_db, companyId, cancellationToken);
    }

    /// <summary>
    /// The company's "New member" role (created on first use): no permissions of its own. New people start with what
    /// the company's Everyone team gives everyone (by default: browse the product catalog without reading data, and
    /// WorkIQ); the rest is granted.
    /// </summary>
    public static async Task<long> NewMemberRoleIdAsync(AppDbContext db, long companyId, CancellationToken cancellationToken = default)
    {
        var baseline = await db.Roles.Where(r => r.CompanyId == companyId && r.Name == NewMemberRole).OrderBy(r => r.Id).FirstOrDefaultAsync(cancellationToken);
        if (baseline != null) return baseline.Id;
        baseline = new RoleDB
        {
            CompanyId = companyId, Name = NewMemberRole, Status = "active",
            Note = "Given to people when they first sign in. Holds no permissions itself: everyone starts with the Everyone team's baseline.",
            Scopes = new Dictionary<string, List<string>>(),
        };
        db.Roles.Add(baseline);
        await db.SaveChangesAsync(cancellationToken);
        return baseline.Id;
    }

    public const string NewMemberRole = "New member";

    private bool IsBootstrapSuperadmin(string provider, string emailNormalized) =>
        _provisioning.BootstrapSuperadminEmails.Any(e => string.Equals(e?.Trim(), emailNormalized, StringComparison.OrdinalIgnoreCase))
        && _provisioning.BootstrapProviders.Any(p => string.Equals(p?.Trim(), provider, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Creates (or reuses) the bootstrap company, a full-access Superadmin role and the user, and grants backoffice
    /// admin — all in one transaction so a failure leaves nothing half-created.
    /// </summary>
    private async Task<UserDB> BootstrapSuperadminAsync(string email, string? name, string? picture, CancellationToken ct)
    {
        var strategy = _db.Database.CreateExecutionStrategy();
        var userId = await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            CompanyDB company;
            if (_provisioning.BootstrapCompanyId is long configuredId && configuredId > 0)
            {
                company = await _db.Companies.FirstOrDefaultAsync(c => c.Id == configuredId, ct)
                    ?? throw new InvalidOperationException(
                        $"Authentication:Provisioning:BootstrapCompanyId {configuredId} does not exist in the database.");
            }
            else
            {
                company = new CompanyDB
                {
                    Name = _provisioning.BootstrapCompanyName,
                    Status = "active",
                    Address = string.Empty,
                    Note = "Created by superadmin bootstrap.",
                    Email = email,
                    Phone = string.Empty,
                    CreatedDate = DateTime.UtcNow,
                    Departments = DefaultDomains.Create(_provisioning.BootstrapIndustry),
                    Industry = DefaultDomains.FindIndustry(_provisioning.BootstrapIndustry)?.Key,
                };
                _db.Companies.Add(company);
                await _db.SaveChangesAsync(ct);
            }

            var allScopes = GovernancePermissionDictionary.AsScopePermissionLookup()
                .ToDictionary(kvp => kvp.Key, kvp => kvp.Value.Keys.ToList());
            var roleName = _provisioning.BootstrapRoleName;
            var roleLower = roleName.ToLowerInvariant();

            var role = await _db.Roles.FirstOrDefaultAsync(r => r.CompanyId == company.Id && r.Name.ToLower() == roleLower, ct);
            if (role is null)
            {
                role = new RoleDB
                {
                    CompanyId = company.Id,
                    Name = roleName,
                    Status = "active",
                    Note = "Full access (superadmin bootstrap).",
                    Scopes = allScopes,
                };
                _db.Roles.Add(role);
            }
            else
            {
                role.Scopes = allScopes; // keep it full-access as the permission catalog grows
            }
            await _db.SaveChangesAsync(ct);

            var newUser = new UserDB
            {
                CompanyId = company.Id,
                Name = string.IsNullOrWhiteSpace(name) ? email.Split('@')[0] : name!,
                Email = email,
                Image = picture,
                Status = "active",
                RoleId = role.Id,
                CreatedDate = DateTime.UtcNow,
            };
            _db.Users.Add(newUser);
            await _db.SaveChangesAsync(ct);

            newUser.OwnerId = newUser.Id;
            role.OwnerId ??= newUser.Id;
            company.OwnerId ??= newUser.Id;

            var emailLower = email.Trim().ToLowerInvariant();
            if (!await _db.BOAdmins.AnyAsync(a => a.Email.ToLower() == emailLower, ct))
            {
                _db.BOAdmins.Add(new BOAdmin
                {
                    Name = newUser.Name,
                    Email = email,
                    Status = "active",
                    Note = "Created by superadmin bootstrap.",
                });
            }

            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return newUser.Id;
        });

        _db.ChangeTracker.Clear();
        return await _db.Users.Include(u => u.Role).FirstAsync(u => u.Id == userId, ct);
    }

    private bool IsBlockedStatus(string status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return false;
        var s = status.Trim().ToLowerInvariant();
        return _provisioning.BlockedUserStatuses.Any(b => b.Trim().ToLowerInvariant() == s);
    }
}
