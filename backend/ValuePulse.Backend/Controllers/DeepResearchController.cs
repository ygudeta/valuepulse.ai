using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// PulseIQ Deep research: the editable plan. The plan is made in the chat; here the person's edits are checked against
/// what they may use, then approved (the next Deep research turn of that chat runs exactly this plan), its progress is
/// read per step, and the finished report is saved to WorkIQ.
/// </summary>
[Route("pulseiq/research")]
[ApiController]
public sealed class DeepResearchController : ControllerBase
{
    private readonly DeepResearchStore _store;
    private readonly DeepResearchAccess _rules;
    private readonly ICurrentUserContext _me;
    private readonly WorkIqService _files;

    public DeepResearchController(DeepResearchStore store, DeepResearchAccess rules, ICurrentUserContext me, WorkIqService files)
    { _store = store; _rules = rules; _me = me; _files = files; }

    public sealed class ApproveBody { public List<ResearchStep> Steps { get; set; } = new(); }

    /// <summary>What a step can look at: the data products this person can use, their documents and meetings, the web.</summary>
    [HttpGet("sources")]
    public async Task<ActionResult> Sources(CancellationToken ct) =>
        Ok(new { data = await _rules.SourcesAsync(_me.CompanyId, User, ct) });

    /// <summary>The plan and each step's progress (waiting, running, done, failed, skipped).</summary>
    [HttpGet("plans/{id}")]
    public ActionResult Plan(string id)
    {
        var plan = _store.Get(id, _me.UserId);
        if (plan == null) return NotFound(new { message = DeepResearchStore.ExpiredMessage, expired = true });
        lock (plan.Gate) return Ok(new { data = plan });
    }

    /// <summary>
    /// Approve the plan with the person's edits. At most 8 steps; every data step must be on a product they can use, or
    /// the whole plan is refused and nothing is queried.
    /// </summary>
    [HttpPost("plans/{id}/approve")]
    public async Task<ActionResult> Approve(string id, [FromBody] ApproveBody body, CancellationToken ct)
    {
        var plan = _store.Get(id, _me.UserId);
        if (plan == null) return NotFound(new { message = DeepResearchStore.ExpiredMessage, expired = true });
        if (plan.Phase != ResearchPlanState.Planned)
            return Conflict(new { message = "This plan was already approved or has run. Ask the question again for a new plan." });
        var bad = DeepResearchRules.Check(body?.Steps);
        if (bad != null) return BadRequest(new { message = bad });
        var usable = (await _rules.ProductsAsync(_me.CompanyId, User, ct)).ToDictionary(p => p.ProductId ?? 0, p => p.Name);
        var steps = body!.Steps;
        for (var i = 0; i < steps.Count; i++)
        {
            if (steps[i].Source.Kind == ResearchSource.Product)
            {
                if (steps[i].Source.ProductId is not long pid || !usable.TryGetValue(pid, out var name))
                    return StatusCode(403, new { message = $"Step {i + 1} uses a data product you can't use. Change its source or remove the step." });
                steps[i].Source.Name = name;
            }
            DeepResearchRules.Tidy(steps[i], i + 1);
        }
        lock (plan.Gate)
        {
            // one atomic Planned -> Approved step: a second approval, or one that arrives once the run has taken the plan,
            // can never replace the steps that were validated and approved
            if (plan.Phase != ResearchPlanState.Planned)
                return Conflict(new { message = "This plan was already approved or has run. Ask the question again for a new plan." });
            plan.Steps = steps;
            plan.Phase = ResearchPlanState.Approved;
            plan.Created = DateTime.UtcNow;
            return Ok(new { data = plan });
        }
    }

    /// <summary>Save the finished report as a WorkIQ document (Word) in the person's PulseIQ / Research folder.</summary>
    [HttpPost("plans/{id}/save")]
    public async Task<ActionResult> Save(string id, CancellationToken ct)
    {
        var plan = _store.Get(id, _me.UserId);
        if (plan == null) return NotFound(new { message = DeepResearchStore.ExpiredMessage, expired = true });
        if (string.IsNullOrWhiteSpace(plan.ReportMarkdown)) return Conflict(new { message = "The report isn't ready yet." });
        if (plan.SavedUrl != null) return Ok(new { data = new { url = plan.SavedUrl } });
        var title = string.IsNullOrWhiteSpace(plan.ReportTitle) ? "Deep research report" : plan.ReportTitle.Trim();
        // marked as a research report: later research runs never quote it back as one of the person's documents
        var bytes = DeepResearchDocuments.MarkAsReport(AgentOfficeFiles.Docx(title, plan.ReportMarkdown, "PulseIQ"));
        var folder = await _files.FolderPathAsync(_me.CompanyId, _me.UserId, DeepResearchDocuments.ReportFolder, ct);
        var name = System.Text.RegularExpressions.Regex.Replace(title, @"[\\/:*?""<>|]+", " ").Trim();
        var file = await _files.CreateFileAsync(_me.CompanyId, _me.UserId, folder, (name.Length > 120 ? name[..120] : name) + ".docx", new MemoryStream(bytes), ct);
        plan.SavedUrl = $"/workiq/file/{file.Id}";
        return Ok(new { data = new { url = plan.SavedUrl, name = file.Name } });
    }
}
