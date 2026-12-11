using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Security;

public sealed class BackofficeAdminRequirement : IAuthorizationRequirement
{
}

public sealed class BackofficeAdminHandler : AuthorizationHandler<BackofficeAdminRequirement>
{
    private readonly AppDbContext _db;

    public BackofficeAdminHandler(AppDbContext db)
    {
        _db = db;
    }

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, BackofficeAdminRequirement requirement)
    {
        var email = context.User?.FindFirst(ClaimTypes.Email)?.Value;

        if (string.IsNullOrWhiteSpace(email))
        {
            var userIdValue = context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (long.TryParse(userIdValue, out var userId))
            {
                email = await _db.Users
                    .AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => u.Email)
                    .FirstOrDefaultAsync();
            }
        }

        if (!string.IsNullOrWhiteSpace(email))
        {
            var normalized = email.Trim().ToLowerInvariant();
            var isAdmin = await _db.BOAdmins.AsNoTracking().AnyAsync(a => a.Email.ToLower() == normalized);
            if (isAdmin)
            {
                context.Succeed(requirement);
                return;
            }
        }

        context.Fail();
    }
}
