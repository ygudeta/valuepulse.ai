using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;
using ValuePulse.Backend.Models.API.Backoffice;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Backoffice
{
    public interface IBackofficeCompanyProvisioningService
    {
        Task<CompanyDB> ProvisionAsync(BOCompanyPayload payload, long actingUserId, CancellationToken ct = default);
    }

    public sealed class BackofficeCompanyProvisioningService : IBackofficeCompanyProvisioningService
    {
        private readonly AppDbContext _db;
        private readonly BackofficeOptions _options;
        private readonly ILogger<BackofficeCompanyProvisioningService> _logger;

        public BackofficeCompanyProvisioningService(AppDbContext db, IOptions<BackofficeOptions> options, ILogger<BackofficeCompanyProvisioningService> logger)
        {
            _db = db;
            _options = options.Value;
            _logger = logger;
        }

        public async Task<CompanyDB> ProvisionAsync(BOCompanyPayload payload, long actingUserId, CancellationToken ct = default)
        {
            var templateCompanyId = await ResolveTemplateCompanyIdAsync(ct);

            var templateCompany = await _db.Companies
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == templateCompanyId, ct);

            if (templateCompany == null)
                throw new InvalidOperationException($"Template company {templateCompanyId} not found.");

            // Chosen industry wins (core + industry domains); otherwise copy the template's domains,
            // falling back to the core set when the template has none.
            var industry = DefaultDomains.FindIndustry(payload.Industry);
            var templateDepartments = industry != null
                ? DefaultDomains.Create(industry.Key)
                : templateCompany.Departments is { Count: > 0 } existing
                    ? existing.ToList()
                    : DefaultDomains.Create();
            var templateRoles = await _db.Roles
                .AsNoTracking()
                .Where(r => r.CompanyId == templateCompanyId)
                .ToListAsync(ct);

            var departmentIdMap = await EnsureDepartmentsAsync(templateDepartments, ct);

            var newCompany = new CompanyDB
            {
                Name = payload.Name,
                Email = payload.Email,
                Phone = payload.Phone,
                Status = payload.Status,
                Note = payload.Note,
                Handle = payload.Handle,
                Industry = industry?.Key,
                Address = string.Empty,
                CreatedDate = DateTime.UtcNow,
                Departments = departmentIdMap.Values.ToList()
            };

            _db.Companies.Add(newCompany);
            await _db.SaveChangesAsync(ct);

            var roleIdMap = await CopyRolesAsync(templateRoles, newCompany.Id, actingUserId, ct);
            var superadminRole = await EnsureSuperadminRoleAsync(newCompany.Id, actingUserId, roleIdMap, ct);
            roleIdMap[superadminRole.Name.ToLowerInvariant()] = superadminRole.Id;

            await CreateCustodianUserAsync(payload.Custodian, newCompany.Id, superadminRole.Id, departmentIdMap, ct);

            return newCompany;
        }

        private async Task<long> ResolveTemplateCompanyIdAsync(CancellationToken ct)
        {
            if (_options.TemplateCompanyId.HasValue && _options.TemplateCompanyId.Value > 0)
            {
                var configured = _options.TemplateCompanyId.Value;
                if (await _db.Companies.AsNoTracking().AnyAsync(c => c.Id == configured, ct))
                    return configured;

                _logger.LogWarning("Configured TemplateCompanyId {TemplateCompanyId} not found; falling back to first company.", configured);
            }

            var first = await _db.Companies.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Id).FirstOrDefaultAsync(ct);
            if (first == 0)
                throw new InvalidOperationException("No template company exists in the database.");

            return first;
        }

        private async Task<Dictionary<string, Department>> EnsureDepartmentsAsync(List<Department> templateDepartments, CancellationToken ct)
        {
            var result = new Dictionary<string, Department>(StringComparer.OrdinalIgnoreCase);

            foreach (var d in templateDepartments)
            {
                var copy = new Department
                {
                    Id = Guid.NewGuid().ToString(),
                    Name = d.Name,
                    Short = d.Short,
                    Symbol = d.Symbol,
                    Color = d.Color
                };
                result[d.Name] = copy;
            }

            if (!result.ContainsKey(_options.CustodianDepartmentName))
            {
                result[_options.CustodianDepartmentName] = new Department
                {
                    Id = Guid.NewGuid().ToString(),
                    Name = _options.CustodianDepartmentName,
                    Short = "MGMT"
                };
            }

            return result;
        }

        private async Task<Dictionary<string, long>> CopyRolesAsync(List<RoleDB> templateRoles, long newCompanyId, long actingUserId, CancellationToken ct)
        {
            var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

            foreach (var template in templateRoles)
            {
                var role = new RoleDB
                {
                    CompanyId = newCompanyId,
                    OwnerId = actingUserId,
                    Name = template.Name,
                    Status = template.Status,
                    Note = template.Note,
                    Scopes = CloneScopes(template.Scopes)
                };
                _db.Roles.Add(role);
                await _db.SaveChangesAsync(ct);
                map[role.Name] = role.Id;
            }

            return map;
        }

        private async Task<RoleDB> EnsureSuperadminRoleAsync(long newCompanyId, long actingUserId, Dictionary<string, long> copiedRoleMap, CancellationToken ct)
        {
            var name = _options.CustodianRoleName;
            var nameLower = name.ToLowerInvariant();

            if (copiedRoleMap.TryGetValue(nameLower, out var copiedRoleId))
            {
                var copied = await _db.Roles.FirstOrDefaultAsync(r => r.Id == copiedRoleId && r.CompanyId == newCompanyId, ct);
                if (copied != null)
                {
                    copied.Note = "Backoffice-provisioned super administrator.";
                    copied.Scopes = GovernancePermissionDictionary.AsScopePermissionLookup()
                        .ToDictionary(kvp => kvp.Key, kvp => kvp.Value.Keys.ToList());
                    await _db.SaveChangesAsync(ct);
                    return copied;
                }
            }

            var existing = await _db.Roles
                .FirstOrDefaultAsync(r => r.CompanyId == newCompanyId && r.Name.ToLower() == nameLower, ct);

            if (existing != null) return existing;

            var allScopes = GovernancePermissionDictionary.AsScopePermissionLookup()
                .ToDictionary(
                    kvp => kvp.Key,
                    kvp => kvp.Value.Keys.ToList());

            var role = new RoleDB
            {
                CompanyId = newCompanyId,
                OwnerId = actingUserId,
                Name = name,
                Status = "active",
                Note = "Backoffice-provisioned super administrator.",
                Scopes = allScopes
            };

            _db.Roles.Add(role);
            await _db.SaveChangesAsync(ct);
            return role;
        }

        private async Task CreateCustodianUserAsync(Models.API.Backoffice.BOCustodian custodian, long companyId, long roleId, Dictionary<string, Department> departments, CancellationToken ct)
        {
            var dept = departments.GetValueOrDefault(_options.CustodianDepartmentName) ?? departments.Values.First();

            var user = new UserDB
            {
                CompanyId = companyId,
                RoleId = roleId,
                DepartmentId = dept.Id,
                Name = custodian.Name,
                Email = custodian.Email,
                Status = "active",
                CreatedDate = DateTime.UtcNow
            };

            _db.Users.Add(user);
            await _db.SaveChangesAsync(ct);
        }

        private static Dictionary<string, List<string>>? CloneScopes(Dictionary<string, List<string>>? scopes)
        {
            if (scopes == null) return null;
            return scopes.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.ToList());
        }
    }
}
