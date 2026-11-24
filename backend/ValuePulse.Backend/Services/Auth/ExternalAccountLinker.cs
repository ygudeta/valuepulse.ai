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

    public ExternalAccountLinker(AppDbContext db, IOptions<AuthProvisioningOptions> provisioning)
    {
        _db = db;
        _provisioning = provisioning.Value;
    }

    public async Task<LinkedUserResult> LinkOrGetUserAsync(
        string provider,
        string providerKey,
        string email,
        string? name,
        string? picture,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(provider))
            throw new ArgumentException("Provider is required.", nameof(provider));
        if (string.IsNullOrWhiteSpace(providerKey))
            throw new ArgumentException("Provider key is required.", nameof(providerKey));
        if (string.IsNullOrWhiteSpace(email))
            throw new UnauthorizedAccessException("A verified email is required to sign in.");

        var emailNormalized = email.Trim().ToLowerInvariant();

        var existingLink = await _db.UserExternalLogins
            .Include(x => x.User!)
            .ThenInclude(u => u.Role)
            .FirstOrDefaultAsync(
                x => x.Provider == provider && x.ProviderKey == providerKey,
                cancellationToken);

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

            if (user is null && IsBootstrapSuperadmin(provider, emailNormalized))
                user = await BootstrapSuperadminAsync(email, name, picture, cancellationToken);

            if (user is null && _provisioning.AutoProvisionUsers)
            {
                if (_provisioning.DefaultCompanyId is null)
                    throw new InvalidOperationException(
                        "Authentication:Provisioning:AutoProvisionUsers is enabled but DefaultCompanyId is not set.");

                var companyId = _provisioning.DefaultCompanyId.Value;
                if (!await _db.Companies.AsNoTracking().AnyAsync(c => c.Id == companyId, cancellationToken))
                    throw new InvalidOperationException(
                        $"Authentication:Provisioning:DefaultCompanyId {companyId} does not exist in the database.");

                var roleId = await ResolveProvisionRoleIdAsync(companyId, cancellationToken);

                var displayName = string.IsNullOrWhiteSpace(name)
                    ? email.Split('@')[0]
                    : name!;
                user = new UserDB
                {
                    CompanyId = companyId,
                    Name = displayName,
                    Email = email,
                    Image = picture,
                    Status = "active",
                    RoleId = roleId,
                    CreatedDate = DateTime.UtcNow,
                };
                _db.Users.Add(user);
                await _db.SaveChangesAsync(cancellationToken);
                await _db.Entry(user).Reference(u => u.Role).LoadAsync(cancellationToken);
            }

            if (user is null)
                throw new UnauthorizedAccessException(
                    "No ValuePulse user is linked to this account. Ask an administrator to create your account or link your email.");

            _db.UserExternalLogins.Add(new UserExternalLoginDB
            {
                UserId = user.Id,
                Provider = provider,
                ProviderKey = providerKey,
                CreatedDate = DateTime.UtcNow,
            });
            await _db.SaveChangesAsync(cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(picture) && user.Image != picture)
        {
            user.Image = picture;
            await _db.SaveChangesAsync(cancellationToken);
        }

        if (IsBlockedStatus(user.Status))
            throw new UnauthorizedAccessException("This account is not allowed to sign in.");

        var role = user.Role ?? await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user.RoleId, cancellationToken);
        return new LinkedUserResult { User = user, Role = role };
    }

    /// <summary>
    /// Uses configured <see cref="AuthProvisioningOptions.DefaultRoleId"/> when it exists in <c>Roles</c>;
    /// otherwise resolves by <see cref="AuthProvisioningOptions.DefaultProvisionRoleName"/> (default Admin) within the company, then globally.
    /// </summary>
    private async Task<long> ResolveProvisionRoleIdAsync(long companyId, CancellationToken cancellationToken)
    {
        var configured = _provisioning.DefaultRoleId;
        if (configured is long cfg && cfg > 0 && await _db.Roles.AsNoTracking().AnyAsync(r => r.Id == cfg, cancellationToken))
            return cfg;

        // an explicitly configured role name, in this company only
        if (!string.IsNullOrWhiteSpace(_provisioning.DefaultProvisionRoleName))
        {
            var wanted = _provisioning.DefaultProvisionRoleName.Trim().ToLowerInvariant();
            var named = await _db.Roles.AsNoTracking()
                .Where(r => r.CompanyId == companyId && r.Name != null && r.Name.ToLower() == wanted)
                .OrderBy(r => r.Id).FirstOrDefaultAsync(cancellationToken);
            if (named != null) return named.Id;
        }

        // otherwise "New member": no permissions of its own. New people start with what the company's Everyone team
        // gives everyone (by default: browse the product catalog without reading data, and WorkIQ); the rest is granted.
        var baseline = await _db.Roles.Where(r => r.CompanyId == companyId && r.Name == NewMemberRole).OrderBy(r => r.Id).FirstOrDefaultAsync(cancellationToken);
        if (baseline != null) return baseline.Id;
        baseline = new RoleDB
        {
            CompanyId = companyId, Name = NewMemberRole, Status = "active",
            Note = "Given to people when they first sign in. Holds no permissions itself: everyone starts with the Everyone team's baseline.",
            Scopes = new Dictionary<string, List<string>>(),
        };
        _db.Roles.Add(baseline);
        await _db.SaveChangesAsync(cancellationToken);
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
