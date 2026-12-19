using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Approvals;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>An agent's daily and monthly AI budget (the Budget panel on its page), and asking for more.</summary>
public sealed partial class AgentsController
{
    public sealed record BudgetPayload(decimal? DailyUsd, decimal? MonthlyUsd);
    public sealed record SpendRequestPayload(string? Period, decimal? Amount, string? Reason);

    /// <summary>The agent's manager or responsible person: they may set its budget and ask for more.</summary>
    private async Task<bool> IsOwnerAsync(long agentId)
    {
        var sp = await _db.ServicePrincipals.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == agentId && p.CompanyId == _current.CompanyId);
        var manager = (await _profiles.ForCompanyAsync(_current.CompanyId)).GetValueOrDefault(agentId)?.ManagerId;
        return _current.UserId != 0 && (sp?.OwnerUserId == _current.UserId || manager == _current.UserId);
    }

    private async Task<object> BudgetDtoAsync(long id)
    {
        var v = await _budgets.GetAsync(_current.CompanyId, id);
        var owner = await IsOwnerAsync(id);
        object P(BudgetPeriod p) => new { limit = p.Limit, spent = p.Spent, unknownCost = p.UnknownCost, state = p.State };
        return new
        {
            daily = P(v.Daily), monthly = P(v.Monthly), state = v.State, heldEvents = v.HeldEvents, fromProfile = v.FromProfile,
            canEdit = CanEdit || owner, canRequest = owner && _approvals != null, pendingRequestId = await _budgets.PendingRequestAsync(_current.CompanyId, id),
        };
    }

    [HttpGet("{id:long}/budget")]
    public async Task<IActionResult> GetBudget(long id)
    {
        if (await FindAsync(id) is not { } user) return NotFound();
        if (!CanView && !await IsOwnerAsync(id)) return NoView();
        // the owner opening the panel is also when a limit that was already crossed gets its one notice
        await _budgets.WarnIfDueAsync(_current.CompanyId, user.Id);
        return Ok(await BudgetDtoAsync(id));
    }

    [HttpPut("{id:long}/budget")]
    public async Task<IActionResult> SetBudget(long id, [FromBody] BudgetPayload? p)
    {
        if (await FindAsync(id) is not { } user) return NotFound();
        if (!CanEdit && !await IsOwnerAsync(id)) return StatusCode(403, new { message = "Only people who manage agents, or the agent's manager, can change its budget." });
        if (p == null) return Bad("Send the daily and monthly limits.");
        try { await _budgets.SetAsync(_current.CompanyId, user.Id, p.DailyUsd, p.MonthlyUsd, _current.UserId); }
        catch (AgentBudgetException e) { return StatusCode(e.Status, new { message = e.Message }); }
        await _budgets.WarnIfDueAsync(_current.CompanyId, user.Id);
        return Ok(await BudgetDtoAsync(id));
    }

    /// <summary>The owner asks for more: a Spend request in the approvals inbox, decided by someone else.</summary>
    [HttpPost("{id:long}/budget/request")]
    public async Task<IActionResult> RequestMoreBudget(long id, [FromBody] SpendRequestPayload? p)
    {
        if (await FindAsync(id) is not { } user) return NotFound();
        if (!await IsOwnerAsync(id)) return StatusCode(403, new { message = "Only the agent's manager can ask for more budget." });
        if (_approvals == null) return StatusCode(503, new { message = "Approvals are not available." });
        var period = p?.Period?.Trim().ToLowerInvariant();
        if (period is not ("daily" or "monthly")) return Bad("Choose the daily or the monthly limit.");
        if (p!.Amount is not decimal amount || amount <= 0 || amount > AgentBudgetService.MaxLimit) return Bad("Enter an amount above 0 and up to 100,000 USD.");
        var reason = p.Reason?.Trim() ?? "";
        if (reason.Length is 0 or > 2000) return Bad("Say why more budget is needed, in up to 2,000 characters.");
        var v = await _budgets.GetAsync(_current.CompanyId, id);
        var current = period == "daily" ? v.Daily : v.Monthly;
        if (current.Limit == null) return Bad($"This agent has no {period} limit, so there is nothing to raise.");
        if (await _budgets.PendingRequestAsync(_current.CompanyId, id) != null) return Conflict(new { message = "A request for this agent is already waiting for a decision." });
        var (name, _) = AgentRules.Split(user.Name);
        var title = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{name}: raise {period} budget by ${amount:0.00} (limit ${current.Limit:0.00}, spent ${current.Spent:0.00})");
        try
        {
            var requestId = await _approvals.CreateSpendRequestAsync(_current.CompanyId, _current.UserId, title, reason,
                AgentBudgetService.RaiseAction(period, user.Id, amount, current.Limit, current.Spent), HttpContext.RequestAborted);
            return Ok(new { requestId });
        }
        catch (ApprovalException e) { return StatusCode(e.Status, new { message = e.Message }); }
    }
}
