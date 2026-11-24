using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.API.Workflow;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Service.Jobs;

/// <summary>
/// Seeds sample users and workflow requests for local/testing; invoked via Hangfire only.
/// </summary>
[Queue("default")]
public class WorkflowSampleSeedService
{
    private readonly AppDbContext _context;
    private readonly ILogger<WorkflowSampleSeedService> _logger;
    private readonly WorkflowSampleSeedOptions _opts;

    public WorkflowSampleSeedService(
        AppDbContext context,
        ILogger<WorkflowSampleSeedService> logger,
        IOptions<WorkflowSampleSeedOptions> options)
    {
        _context = context;
        _logger = logger;
        _opts = options.Value;
    }

    /// <summary>Realistic display names and distinct email domains (one domain per user).</summary>
    private static readonly (string Name, string Email)[] SeedUserProfiles =
    {
        ("Marcus Johnson", "marcus.johnson@northwind-trading.com"),
        ("Sarah Chen", "sarah.chen@contoso-logistics.io"),
        ("David Okonkwo", "david.okonkwo@fabricated-data.co.uk"),
        ("Emily Rodriguez", "emily.rodriguez@acmeanalytics.net"),
        ("James Park", "james.park@vertex-solutions.com"),
        ("Priya Patel", "priya.patel@bluehorizon.tech"),
        ("Michael O'Brien", "michael.obrien@evergreen-corp.com"),
        ("Aisha Rahman", "aisha.rahman@summit-partners.org"),
        ("Thomas Nguyen", "thomas.nguyen@pacific-rim.io"),
        ("Rachel Williams", "rachel.williams@globalretail.com")
    };

    [JobDisplayName("Workflow sample data seed")]
    public async Task RunSeedAsync()
    {
        var approver = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == _opts.ApproverUserId);
        if (approver == null)
        {
            _logger.LogError("Workflow seed aborted: approver user {ApproverId} not found.", _opts.ApproverUserId);
            return;
        }

        var approverLight = new UserLight
        {
            Id = approver.Id.ToString(),
            Name = approver.Name,
            Email = approver.Email,
            Status = approver.Status
        };

        var company = await _context.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == _opts.CompanyId);
        if (company?.Departments == null || company.Departments.Count == 0)
        {
            _logger.LogWarning("Company {CompanyId} has no departments; users will get null DepartmentId.", _opts.CompanyId);
        }

        var departmentIds = company?.Departments?.Select(d => d.Id).Where(id => !string.IsNullOrEmpty(id)).ToList() ?? new List<string>();

        var seedUserIds = await EnsureSeedUsersAsync(departmentIds, approver.RoleId);

        var assetProducts = await _context.Products
            .Where(p => p.CompanyId == _opts.CompanyId && p.Kit == "asset")
            .Select(p => p.Id)
            .ToListAsync();

        var threeSixtyProducts = await _context.Products
            .Where(p => p.CompanyId == _opts.CompanyId && p.Kit == "360")
            .Select(p => p.Id)
            .ToListAsync();

        var rnd = Random.Shared;
        var created = 0;
        var approved = 0;
        var rejected = 0;

        foreach (var productId in assetProducts)
        {
            var pReject = rnd.NextDouble() * (0.40 - 0.05) + 0.05;
            for (var i = 0; i < 5; i++)
            {
                var w = CreateWorkflowRow(productId, seedUserIds, rnd);
                _context.Workflows.Add(w);
                await _context.SaveChangesAsync();
                created++;
                if (ApplyRandomOutcome(w, pReject, approverLight, rnd))
                    rejected++;
                else
                    approved++;
                await _context.SaveChangesAsync();
            }
        }

        foreach (var productId in threeSixtyProducts)
        {
            var pReject = rnd.NextDouble() * (0.38 - 0.03) + 0.03;
            for (var i = 0; i < 5; i++)
            {
                var w = CreateWorkflowRow(productId, seedUserIds, rnd);
                _context.Workflows.Add(w);
                await _context.SaveChangesAsync();
                created++;
                if (ApplyRandomOutcome(w, pReject, approverLight, rnd))
                    rejected++;
                else
                    approved++;
                await _context.SaveChangesAsync();
            }
        }

        if (threeSixtyProducts.Count > 0)
        {
            for (var i = 0; i < 10; i++)
            {
                var productId = threeSixtyProducts[i % threeSixtyProducts.Count];
                var pReject = rnd.NextDouble() * (0.38 - 0.03) + 0.03;
                var w = CreateWorkflowRow(productId, seedUserIds, rnd);
                _context.Workflows.Add(w);
                await _context.SaveChangesAsync();
                created++;
                if (ApplyRandomOutcome(w, pReject, approverLight, rnd))
                    rejected++;
                else
                    approved++;
                await _context.SaveChangesAsync();
            }
        }
        else
        {
            _logger.LogWarning("No 360 products for company {CompanyId}; skipped extra 10 workflows.", _opts.CompanyId);
        }

        _logger.LogInformation(
            "Workflow seed finished: workflows={Created}, approved={Approved}, rejected={Rejected}, assetProducts={A}, threeSixtyProducts={T}",
            created, approved, rejected, assetProducts.Count, threeSixtyProducts.Count);
    }

    private async Task<List<long>> EnsureSeedUsersAsync(IReadOnlyList<string> departmentIds, long roleId)
    {
        var ids = new List<long>();
        var rnd = Random.Shared;

        foreach (var (name, email) in SeedUserProfiles)
        {
            var existing = await _context.Users.FirstOrDefaultAsync(u => u.Email == email);
            if (existing != null)
            {
                ids.Add(existing.Id);
                continue;
            }

            string? deptId = null;
            if (departmentIds.Count > 0)
                deptId = departmentIds[rnd.Next(departmentIds.Count)];

            var user = new UserDB
            {
                CompanyId = _opts.CompanyId,
                Name = name,
                Email = email,
                Status = "active",
                DepartmentId = deptId,
                RoleId = roleId
            };
            _context.Users.Add(user);
            await _context.SaveChangesAsync();
            ids.Add(user.Id);
        }

        return ids;
    }

    private WorkflowDB CreateWorkflowRow(long productId, IReadOnlyList<long> seedUserIds, Random rnd)
    {
        var ownerId = seedUserIds[rnd.Next(seedUserIds.Count)];
        return new WorkflowDB
        {
            Status = "pending",
            ProductId = productId,
            OwnerId = ownerId,
            CompanyId = _opts.CompanyId,
            Initiative = Pick(Initiatives, rnd),
            Justification = Pick(Justifications, rnd),
            Efficacy = Pick(EfficacyLines, rnd),
            Escalated = 0,
            CreatedDate = DateTime.UtcNow,
            Roi = SampleRoi(rnd),
            Saving = SampleSaving(rnd)
        };
    }

    /// <returns>true if rejected</returns>
    private static bool ApplyRandomOutcome(WorkflowDB w, double pReject, UserLight approver, Random rnd)
    {
        if (rnd.NextDouble() < pReject)
        {
            w.Status = "rejected";
            w.Rejection = new WorkflowOperation
            {
                Created = DateTime.UtcNow,
                Note = Pick(RejectionNotes, rnd),
                Owner = approver
            };
            return true;
        }

        w.Status = "approved";
        w.Approval = new WorkflowApprovalOperation
        {
            Created = DateTime.UtcNow,
            Note = Pick(ApprovalNotes, rnd),
            Expiry = DateTime.UtcNow.AddMonths(rnd.Next(3, 13)),
            Owner = approver
        };
        return false;
    }

    private static string Pick(string[] items, Random rnd) => items[rnd.Next(items.Length)];

    private static RoiPayload SampleRoi(Random rnd) => new()
    {
        Time = new RoiDetail { Unit = "weeks", Value = rnd.Next(2, 24) },
        Money = new RoiDetail { Unit = "USD", Value = rnd.Next(5, 95) * 1000d }
    };

    private static SavingPayload SampleSaving(Random rnd) => new()
    {
        Time = new RoiDetail { Unit = "hours", Value = rnd.Next(4, 80) },
        Frequency = "monthly",
        People = rnd.Next(1, 12)
    };

    private static readonly string[] Initiatives =
    {
        "Expand self-service analytics for regional sales",
        "Enable governed access to customer 360 for support teams",
        "Pilot operational KPI dashboard for manufacturing",
        "Consolidate spend reporting across business units",
        "Improve inventory accuracy with shared asset views",
        "Accelerate month-end close with trusted revenue feeds",
        "Support fraud review with cross-product lineage",
        "Roll out HR analytics to people partners",
        "Unify marketing attribution with warehouse metrics",
        "Streamline compliance reporting for EU entities",
        "Reduce duplicate extracts for finance planning",
        "Power field operations with near-real-time telemetry",
        "Deepen partner visibility into fulfillment KPIs",
        "Standardize product performance metrics for GTM",
        "Improve data literacy with curated semantic layer",
        "Enable research cohorts with de-identified joins",
        "Support ESG disclosures with auditable metrics",
        "Tighten IT cost transparency across platforms",
        "Improve customer retention models with richer signals",
        "Strengthen supply chain resilience analytics"
    };

    private static readonly string[] Justifications =
    {
        "Business stakeholders need timely access without ad-hoc extracts.",
        "Current manual process blocks quarterly planning cycles.",
        "Cross-functional teams require a single source of truth.",
        "Regulatory timelines require traceable, approved access paths.",
        "We must reduce duplicate work across analytics squads.",
        "Leadership asked for faster insight turnaround on this domain.",
        "Operational risk is elevated without governed visibility.",
        "Customer-facing teams lack context for escalations.",
        "Finance needs reconcilable numbers tied to certified assets.",
        "Product management wants experiment readouts without delays.",
        "Engineering spend is high due to one-off data pulls.",
        "Security review approved contingent on workflow coverage.",
        "Merger integration depends on shared definitions here.",
        "Field teams operate blind without this integrated view.",
        "Prior pilot showed strong adoption when access was granted.",
        "We are standardizing approvals before expanding headcount.",
        "Data quality improved; ready to broaden consumption safely.",
        "Executive sponsor committed to SLA-backed access.",
        "Reduce ticket volume to the data platform team.",
        "Align with enterprise architecture reference for this subject area."
    };

    private static readonly string[] EfficacyLines =
    {
        "Expected to shorten decision cycles by several weeks.",
        "Likely to cut manual prep effort materially for targeted teams.",
        "Should improve forecast accuracy with fresher inputs.",
        "Anticipated ROI within two quarters based on similar rollouts.",
        "Reduces duplicate pipelines and shadow IT risk.",
        "Improves trust in numbers used in executive reviews.",
        "Enables faster root-cause analysis during incidents.",
        "Supports scalable onboarding for new analysts.",
        "Unlocks cross-sell insights without bespoke requests.",
        "Strengthens audit posture for sensitive metrics.",
        "Cuts time-to-insight for monthly operational reviews.",
        "Improves collaboration between data and business owners.",
        "Reduces latency from question to validated metric.",
        "Helps prioritize backlog with measurable usage signals.",
        "Expected savings in vendor spend from fewer bespoke tools."
    };

    private static readonly string[] ApprovalNotes =
    {
        "Approved under standard enterprise data access policy.",
        "Approved; expiry aligned with project milestone.",
        "Approved with monitoring on consumption patterns.",
        "Approved contingent on existing role assignments.",
        "Approved; please follow change management checklist.",
        "Approved for the requested scope only.",
        "Approved; coordinate with data steward for any expansion.",
        "Approved with quarterly access review.",
        "Approved; aligns with certified product boundaries.",
        "Approved; proceed with documented use cases."
    };

    private static readonly string[] RejectionNotes =
    {
        "Rejected pending clearer business outcome definition.",
        "Rejected; please narrow scope to specific use cases.",
        "Rejected until duplicate request is consolidated.",
        "Rejected; missing required security attestation.",
        "Rejected; product certification not complete for this path.",
        "Rejected; escalate to architecture review next quarter.",
        "Rejected; conflicting priority with freeze window.",
        "Rejected; insufficient stewardship coverage.",
        "Rejected; please attach signed sponsor confirmation.",
        "Rejected pending remediation of open audit findings."
    };
}
