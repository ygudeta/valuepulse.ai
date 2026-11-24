using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.API.Backoffice;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Repository;
using DbAdmin = ValuePulse.Backend.Models.DB.BOAdmin;

namespace ValuePulse.Backend.API.Controllers.Backoffice
{
    [Route("bo/admins")]
    [ApiController]
    [Authorize(Policy = "BackofficeAdmin")]
    public class AdminsController : ControllerBase
    {
        private readonly AppDbContext _context;

        public AdminsController(AppDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<ActionResult<CollectionApiResponse<BOAdminLight>>> List([FromQuery] Query? query, [FromQuery] Filter? filter)
        {
            IQueryable<DbAdmin> dbQuery = _context.BOAdmins.AsNoTracking();

            if (!string.IsNullOrEmpty(query?.Search))
            {
                var s = query.Search.ToLower();
                dbQuery = dbQuery.Where(a => a.Name.ToLower().Contains(s) ||
                                             a.Email.ToLower().Contains(s) ||
                                             (a.Phone != null && a.Phone.ToLower().Contains(s)));
            }

            if (!string.IsNullOrEmpty(filter?.Status))
            {
                dbQuery = dbQuery.Where(a => a.Status.ToLower() == filter.Status.ToLower());
            }

            var totalCount = await dbQuery.CountAsync();

            var isDesc = query?.Order?.ToLower() == "descending" || query?.Order?.ToLower() == "desc";
            dbQuery = query?.Sort?.ToLower() switch
            {
                "name" => isDesc ? dbQuery.OrderByDescending(a => a.Name) : dbQuery.OrderBy(a => a.Name),
                "email" => isDesc ? dbQuery.OrderByDescending(a => a.Email) : dbQuery.OrderBy(a => a.Email),
                "created" => isDesc ? dbQuery.OrderByDescending(a => a.CreatedDate) : dbQuery.OrderBy(a => a.CreatedDate),
                _ => dbQuery.OrderByDescending(a => a.CreatedDate)
            };

            var items = await dbQuery.Skip(query?.Skip ?? 0).Take(query?.Limit ?? 10).ToListAsync();
            var data = items.Select(MapToLight).ToList();

            return Ok(new CollectionApiResponse<BOAdminLight>
            {
                Meta = new MetaCollection { Total = totalCount, Limit = query?.Limit ?? 10, Skip = query?.Skip ?? 0 },
                Data = data
            });
        }

        [HttpGet("{id:guid}")]
        public async Task<ActionResult<DocumentApiResponse<BOAdmin>>> Get(Guid id)
        {
            var admin = await _context.BOAdmins
                .AsNoTracking()
                .Include(a => a.Owner)
                .FirstOrDefaultAsync(a => a.Id == id);

            if (admin == null) return NotFound();

            return Ok(new DocumentApiResponse<BOAdmin>
            {
                Meta = new MetaDocument(),
                Data = await MapToFull(admin)
            });
        }

        [HttpPost]
        public async Task<ActionResult<DocumentApiResponse<BOAdmin>>> Create([FromBody] BOAdminPayload payload)
        {
            var admin = new DbAdmin
            {
                Id = Guid.NewGuid(),
                Name = payload.Name,
                Email = payload.Email,
                Phone = payload.Phone,
                Status = payload.Status,
                Note = payload.Note,
                OwnerId = ParseOptionalGuid(payload.Owner),
                CreatedDate = DateTime.UtcNow
            };

            _context.BOAdmins.Add(admin);
            await _context.SaveChangesAsync();

            var created = await _context.BOAdmins
                .AsNoTracking()
                .Include(a => a.Owner)
                .FirstAsync(a => a.Id == admin.Id);

            return CreatedAtAction(nameof(Get), new { id = admin.Id }, new DocumentApiResponse<BOAdmin>
            {
                Meta = new MetaDocument(),
                Data = await MapToFull(created)
            });
        }

        [HttpPut("{id:guid}")]
        public async Task<ActionResult<DocumentApiResponse<BOAdmin>>> Update(Guid id, [FromBody] BOAdminPayload payload)
        {
            var admin = await _context.BOAdmins.FindAsync(id);
            if (admin == null) return NotFound();

            admin.Name = payload.Name;
            admin.Email = payload.Email;
            admin.Phone = payload.Phone;
            admin.Status = payload.Status;
            admin.Note = payload.Note;
            admin.OwnerId = ParseOptionalGuid(payload.Owner);

            await _context.SaveChangesAsync();

            var updated = await _context.BOAdmins
                .AsNoTracking()
                .Include(a => a.Owner)
                .FirstAsync(a => a.Id == id);

            return Ok(new DocumentApiResponse<BOAdmin>
            {
                Meta = new MetaDocument(),
                Data = await MapToFull(updated)
            });
        }

        [HttpDelete]
        public async Task<IActionResult> Delete([FromBody] BOAdminDeletePayload payload)
        {
            if (payload.Admins == null || !payload.Admins.Any()) return BadRequest("No admin IDs provided.");

            var ids = payload.Admins.Select(ParseGuid).Where(g => g.HasValue).Select(g => g!.Value).ToList();
            if (!ids.Any()) return BadRequest("No valid admin IDs provided.");

            var admins = await _context.BOAdmins.Where(a => ids.Contains(a.Id)).ToListAsync();
            if (!admins.Any()) return NotFound();

            _context.BOAdmins.RemoveRange(admins);
            await _context.SaveChangesAsync();
            return NoContent();
        }

        private static BOAdminLight MapToLight(DbAdmin admin)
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

        private async Task<BOAdmin> MapToFull(DbAdmin admin)
        {
            var full = new BOAdmin
            {
                Id = admin.Id.ToString(),
                Name = admin.Name,
                Email = admin.Email,
                Phone = admin.Phone,
                Status = admin.Status,
                Created = admin.CreatedDate,
                Note = admin.Note
            };

            if (admin.OwnerId.HasValue)
            {
                var owner = admin.Owner ?? await _context.BOAdmins.AsNoTracking().FirstOrDefaultAsync(a => a.Id == admin.OwnerId.Value);
                if (owner != null)
                    full.Owner = MapToLight(owner);
            }

            return full;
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
