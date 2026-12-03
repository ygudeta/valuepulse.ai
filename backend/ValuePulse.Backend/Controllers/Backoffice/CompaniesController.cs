using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Backoffice;
using ValuePulse.Backend.Models.API.Backoffice;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Repository;
using DbCompany = ValuePulse.Backend.Models.DB.BOCompany;
using DbAdmin = ValuePulse.Backend.Models.DB.BOAdmin;
using DbCustodian = ValuePulse.Backend.Models.DB.BOCustodian;

namespace ValuePulse.Backend.API.Controllers.Backoffice
{
    [Route("bo/companies")]
    [ApiController]
    [Authorize(Policy = "BackofficeAdmin")]
    public class CompaniesController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly ICurrentUserContext _currentUser;
        private readonly IBackofficeCompanyProvisioningService _provisioning;

        public CompaniesController(AppDbContext context, ICurrentUserContext currentUser, IBackofficeCompanyProvisioningService provisioning)
        {
            _context = context;
            _currentUser = currentUser;
            _provisioning = provisioning;
        }

        [HttpGet]
        public async Task<ActionResult<CollectionApiResponse<BOCompanyLight>>> List([FromQuery] Query? query, [FromQuery] Filter? filter)
        {
            await ValuePulse.Backend.API.Controllers.Backoffice.BackofficeLink.EnsureAsync(_context, HttpContext.RequestAborted); // tenants made outside the back office
            IQueryable<DbCompany> dbQuery = _context.BOCompanies.AsNoTracking();

            if (!string.IsNullOrEmpty(query?.Search))
            {
                var s = query.Search.ToLower();
                dbQuery = dbQuery.Where(c => c.Name.ToLower().Contains(s) ||
                                             c.Email.ToLower().Contains(s) ||
                                             (c.Phone != null && c.Phone.ToLower().Contains(s)) ||
                                             (c.Note != null && c.Note.ToLower().Contains(s)));
            }

            if (!string.IsNullOrEmpty(filter?.Status))
            {
                dbQuery = dbQuery.Where(c => c.Status.ToLower() == filter.Status.ToLower());
            }

            var totalCount = await dbQuery.CountAsync();

            var isDesc = query?.Order?.ToLower() == "descending" || query?.Order?.ToLower() == "desc";
            dbQuery = query?.Sort?.ToLower() switch
            {
                "name" => isDesc ? dbQuery.OrderByDescending(c => c.Name) : dbQuery.OrderBy(c => c.Name),
                "email" => isDesc ? dbQuery.OrderByDescending(c => c.Email) : dbQuery.OrderBy(c => c.Email),
                "created" => isDesc ? dbQuery.OrderByDescending(c => c.CreatedDate) : dbQuery.OrderBy(c => c.CreatedDate),
                _ => dbQuery.OrderByDescending(c => c.CreatedDate)
            };

            var items = await dbQuery.Skip(query?.Skip ?? 0).Take(query?.Limit ?? 10).ToListAsync();
            var data = items.Select(MapToLight).ToList();

            return Ok(new CollectionApiResponse<BOCompanyLight>
            {
                Meta = new MetaCollection { Total = totalCount, Limit = query?.Limit ?? 10, Skip = query?.Skip ?? 0 },
                Data = data
            });
        }

        [HttpGet("{id:guid}")]
        public async Task<ActionResult<DocumentApiResponse<BOCompany>>> Get(Guid id)
        {
            var company = await _context.BOCompanies
                .AsNoTracking()
                .Include(c => c.Owner)
                .FirstOrDefaultAsync(c => c.Id == id);

            if (company == null) return NotFound();

            return Ok(new DocumentApiResponse<BOCompany>
            {
                Meta = new MetaDocument(),
                Data = await MapToFull(company)
            });
        }

        [HttpPost]
        public async Task<ActionResult<DocumentApiResponse<BOCompany>>> Create([FromBody] BOCompanyPayload payload)
        {
            var realCompany = await _provisioning.ProvisionAsync(payload, _currentUser.UserId);

            var company = new DbCompany
            {
                Id = Guid.NewGuid(),
                Name = payload.Name,
                Email = payload.Email,
                Phone = payload.Phone,
                Status = payload.Status,
                Note = payload.Note,
                OwnerId = ParseOptionalGuid(payload.Owner),
                Custodian = MapCustodian(payload.Custodian),
                CreatedDate = DateTime.UtcNow,
                RealCompanyId = realCompany.Id
            };

            _context.BOCompanies.Add(company);
            await _context.SaveChangesAsync();

            var created = await _context.BOCompanies
                .AsNoTracking()
                .Include(c => c.Owner)
                .FirstAsync(c => c.Id == company.Id);

            return CreatedAtAction(nameof(Get), new { id = company.Id }, new DocumentApiResponse<BOCompany>
            {
                Meta = new MetaDocument(),
                Data = await MapToFull(created)
            });
        }

        [HttpPut("{id:guid}")]
        public async Task<ActionResult<DocumentApiResponse<BOCompany>>> Update(Guid id, [FromBody] BOCompanyPayload payload)
        {
            var company = await _context.BOCompanies.FindAsync(id);
            if (company == null) return NotFound();

            company.Name = payload.Name;
            company.Email = payload.Email;
            company.Phone = payload.Phone;
            company.Status = payload.Status;
            company.Note = payload.Note;
            company.OwnerId = ParseOptionalGuid(payload.Owner);
            company.Custodian = MapCustodian(payload.Custodian);

            await _context.SaveChangesAsync();

            var updated = await _context.BOCompanies
                .AsNoTracking()
                .Include(c => c.Owner)
                .FirstAsync(c => c.Id == id);

            return Ok(new DocumentApiResponse<BOCompany>
            {
                Meta = new MetaDocument(),
                Data = await MapToFull(updated)
            });
        }

        [HttpDelete]
        public async Task<IActionResult> Delete([FromBody] BOCompanyDeletePayload payload)
        {
            if (payload.Companies == null || !payload.Companies.Any()) return BadRequest("No company IDs provided.");

            var ids = payload.Companies.Select(ParseGuid).Where(g => g.HasValue).Select(g => g!.Value).ToList();
            if (!ids.Any()) return BadRequest("No valid company IDs provided.");

            var companies = await _context.BOCompanies.Where(c => ids.Contains(c.Id)).ToListAsync();
            if (!companies.Any()) return NotFound();

            _context.BOCompanies.RemoveRange(companies);
            await _context.SaveChangesAsync();
            return NoContent();
        }

        private static BOCompanyLight MapToLight(DbCompany company)
        {
            return new BOCompanyLight
            {
                Id = company.Id.ToString(),
                Name = company.Name,
                Email = company.Email,
                Phone = company.Phone,
                Status = company.Status,
                Created = company.CreatedDate,
                Note = company.Note,
                CompanyId = company.RealCompanyId,
                Custodian = company.Custodian != null ? new BOCustodian
                {
                    Name = company.Custodian.Name,
                    Email = company.Custodian.Email,
                    Phone = company.Custodian.Phone
                } : new BOCustodian()
            };
        }

        private async Task<BOCompany> MapToFull(DbCompany company)
        {
            var full = new BOCompany
            {
                Id = company.Id.ToString(),
                Name = company.Name,
                Email = company.Email,
                Phone = company.Phone,
                Status = company.Status,
                Created = company.CreatedDate,
                Note = company.Note,
                Custodian = company.Custodian != null ? new BOCustodian
                {
                    Name = company.Custodian.Name,
                    Email = company.Custodian.Email,
                    Phone = company.Custodian.Phone
                } : new BOCustodian()
            };

            if (company.OwnerId.HasValue)
            {
                var owner = company.Owner ?? await _context.BOAdmins.AsNoTracking().FirstOrDefaultAsync(a => a.Id == company.OwnerId.Value);
                if (owner != null)
                    full.Owner = MapAdminToLight(owner);
            }

            return full;
        }

        private static BOAdminLight MapAdminToLight(DbAdmin admin)
        {
            return new BOAdminLight
            {
                Id = admin.Id.ToString(),
                Name = admin.Name,
                Email = admin.Email,
                Phone = admin.Phone,
                Status = admin.Status,
                Created = admin.CreatedDate,
                Note = admin.Note
            };
        }

        private static DbCustodian MapCustodian(BOCustodian? custodian)
        {
            if (custodian == null) return new DbCustodian();
            return new DbCustodian
            {
                Name = custodian.Name,
                Email = custodian.Email,
                Phone = custodian.Phone
            };
        }

        private static Guid? ParseOptionalGuid(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            return Guid.TryParse(value, out var g) ? g : null;
        }

        private static Guid? ParseGuid(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            return Guid.TryParse(value, out var g) ? g : null;
        }
    }
}
