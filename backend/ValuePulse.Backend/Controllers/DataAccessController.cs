using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

public sealed class DataAccessRequestPayload
{
    public long ProductId { get; set; }
    public string? Justification { get; set; }
    public int? Days { get; set; }
}
public sealed class DataAccessDecisionPayload
{
    /// <summary>Approve: when the access ends (default: the days asked for).</summary>
    public DateTime? Until { get; set; }
    public string? Note { get; set; }
}
public sealed class DataAccessExpiryPayload { public DateTime Until { get; set; } }

/// <summary>
/// Read-only data access by request (Access › Access requests) and who has access to data products and assets
/// (Access › Data access). See <see cref="DataAccessRequests"/>.
/// </summary>
[ApiController]
[ValuePulse.Backend.API.Services.ResourceGrants.AuditChanges("DataAccess")]
[Route("access/data")]
public sealed class DataAccessController : ControllerBase
{
    private readonly DataAccessRequests _svc;
    private readonly AccessPolicyOptions _policy;

    public DataAccessController(DataAccessRequests svc, IOptions<AccessPolicyOptions> policy) { _svc = svc; _policy = policy.Value; }

    private async Task<ActionResult> Run<T>(Func<Task<T>> f)
    {
        try { return Ok(await f()); }
        catch (DataAccessException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(403, new { message = string.IsNullOrWhiteSpace(ex.Message) || ex.Message.StartsWith("Attempted") ? "You can't change access to this data product." : ex.Message }); }
        catch (InvalidOperationException ex) { return StatusCode(400, new { message = ex.Message }); }
        catch (KeyNotFoundException) { return StatusCode(404, new { message = "Not found." }); }
    }

    /// <summary>The request form's limits, and whether the caller can approve.</summary>
    [HttpGet("policy")]
    public async Task<ActionResult> Policy([FromQuery] long? productId, CancellationToken ct)
    {
        var (def, max, sens) = await _svc.LimitsAsync(productId, ct);
        return Ok(new { defaultDays = def, maxDays = max, sensitivity = sens, approver = await _svc.DecidesAnyAsync(User, ct), managesDepartments = DataAccessRequests.CanManageDepartments(User), managesDomains = DataAccessRequests.CanManageDomains(User) });
    }

    /// <summary>Why the caller can't read a product's or table's data, and what they can do (the "access needed" panel).</summary>
    [HttpGet("state")]
    public Task<ActionResult> State([FromQuery] long? productId, [FromQuery] string? tableId, CancellationToken ct) =>
        Run(() => _svc.StateAsync(User, productId, tableId, ct));

    // domains (the same records as Company › Domains; "departments" routes kept for older clients)
    [HttpGet("domains")]
    public Task<ActionResult> Domains(CancellationToken ct) => Run(() => _svc.DepartmentsAsync(ct));

    [HttpPost("domains")]
    public Task<ActionResult> CreateDomain([FromBody] DataAccessRequests.DomainInput p, CancellationToken ct) => Run(() => _svc.CreateDomainAsync(User, p, ct));

    [HttpPut("domains/{id}")]
    public Task<ActionResult> UpdateDomain(string id, [FromBody] DataAccessRequests.DomainInput p, CancellationToken ct) => Run(() => _svc.UpdateDomainAsync(User, id, p, ct));

    [HttpDelete("domains/{id}")]
    public Task<ActionResult> DeleteDomain(string id, CancellationToken ct) =>
        Run(async () => { await _svc.DeleteDomainAsync(User, id, ct); return new { deleted = true }; });

    [HttpPut("domains/{id}/groups")]
    public Task<ActionResult> SetDomainGroups(string id, [FromBody] List<DataAccessRequests.DepartmentGroupDto> groups, CancellationToken ct) =>
        Run(() => _svc.SetDepartmentGroupsAsync(User, id, groups ?? new(), ct));

    [HttpGet("departments")]
    public Task<ActionResult> Departments(CancellationToken ct) => Run(() => _svc.DepartmentsAsync(ct));

    [HttpPut("departments/{id}/groups")]
    public Task<ActionResult> SetDepartmentGroups(string id, [FromBody] List<DataAccessRequests.DepartmentGroupDto> groups, CancellationToken ct) =>
        Run(() => _svc.SetDepartmentGroupsAsync(User, id, groups ?? new(), ct));

    [HttpGet("requests")]
    public Task<ActionResult> Requests([FromQuery] string? status, [FromQuery] bool mine = false, CancellationToken ct = default) =>
        Run(() => _svc.ListAsync(User, status, mine, ct));

    [HttpPost("requests")]
    public Task<ActionResult> Create([FromBody] DataAccessRequestPayload p, CancellationToken ct) =>
        Run(() => _svc.CreateAsync(User, p.ProductId, p.Justification, p.Days, ct));

    [HttpPost("requests/{id:long}/approve")]
    public Task<ActionResult> Approve(long id, [FromBody] DataAccessDecisionPayload p, CancellationToken ct) =>
        Run(() => _svc.ApproveAsync(User, id, p.Until, p.Note, ct));

    [HttpPost("requests/{id:long}/reject")]
    public Task<ActionResult> Reject(long id, [FromBody] DataAccessDecisionPayload p, CancellationToken ct) =>
        Run(() => _svc.RejectAsync(User, id, p.Note, ct));

    [HttpPost("requests/{id:long}/withdraw")]
    public Task<ActionResult> Withdraw(long id, CancellationToken ct) => Run(() => _svc.WithdrawAsync(User, id, ct));

    [HttpGet("grants")]
    public Task<ActionResult> Grants([FromQuery] long? productId, CancellationToken ct) => Run(() => _svc.GrantsAsync(User, productId, ct));

    [HttpPut("grants/{grantId:guid}/expiry")]
    public Task<ActionResult> Extend(Guid grantId, [FromBody] DataAccessExpiryPayload p, CancellationToken ct) =>
        Run(async () => { await _svc.ExtendAsync(User, grantId, p.Until, ct); return new { updated = true }; });

    [HttpDelete("grants/{grantId:guid}")]
    public Task<ActionResult> Revoke(Guid grantId, CancellationToken ct) =>
        Run(async () => { await _svc.RevokeAsync(User, grantId, ct); return new { removed = true }; });
}
