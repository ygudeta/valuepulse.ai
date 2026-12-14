using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Loads an existing agent organization, idempotently: the bot id is the external id, admin edits are kept.</summary>
public sealed partial class AgentsController
{
    public sealed record ImportBot(string Bot, string? Name = null, string? Title = null, string? Role = null, JsonElement? PlatformWork = null,
        JsonElement? TrendTopics = null, JsonElement? TrendSources = null, string? DisplayName = null, string? Kind = null, string? Charter = null,
        string? Avatar = null, string? ProfileJson = null);
    public sealed record ImportPayload(List<ImportBot>? Bots, string? Org = null, JsonElement? Routing = null, bool DryRun = false, long? ResponsibleUserId = null);

    private sealed class Planned
    {
        public required ImportBot Bot;
        public required AgentProfileDoc Want;
        public required string Name;
        public required string Team;
        public required string Department;
        public UserDB? User;
        public string Action = "create";
        public readonly List<string> Changes = new();
        public readonly List<string> Conflicts = new();
    }

    private static List<string> Texts(JsonElement? e) => e is not { } v ? new()
        : v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.ToString()).ToList()
        : v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined || v.ToString().Length == 0 ? new() : new() { v.ToString() };

    // the fields an import owns; each is compared with what the last import wrote, so an admin's edit is never overwritten
    private static readonly (string Name, Func<AgentProfileDoc, string> Get, Action<AgentProfileDoc, string> Set)[] Imported =
    {
        Field("title", d => d.Title, (d, v) => d.Title = v),
        Field("skills", d => d.Skills, (d, v) => d.Skills = v),
        Field("charter", d => d.Charter, (d, v) => d.Charter = v),
        Field("catalog role", d => d.CatalogKey, (d, v) => d.CatalogKey = v),
        Field("triggers", d => d.Triggers, (d, v) => d.Triggers = v),
        Field("platform work", d => d.PlatformWork, (d, v) => d.PlatformWork = v),
        Field("trend topics", d => d.TrendTopics, (d, v) => d.TrendTopics = v),
        Field("trend sources", d => d.TrendSources, (d, v) => d.TrendSources = v),
        Field("department", d => d.DepartmentId, (d, v) => d.DepartmentId = v),
        Field("manager", d => d.ManagerId, (d, v) => d.ManagerId = v),
        Field("source", d => d.Source, (d, v) => d.Source = v),
        // from the agent's catalog role; an admin's edit on the agent page is kept and reported (A26)
        Field("budget", d => d.DailyBudgetUsd, (d, v) => d.DailyBudgetUsd = v),
    };

    private static (string, Func<AgentProfileDoc, string>, Action<AgentProfileDoc, string>) Field<T>(string name, Func<AgentProfileDoc, T> get, Action<AgentProfileDoc, T> set) =>
        (name, d => JsonSerializer.Serialize(get(d)), (d, v) => set(d, JsonSerializer.Deserialize<T>(v)!));

    private static bool IsBlank(string json) => json is "null" or "\"\"" or "[]" or "{}";

    private async Task<string?> ImporterProblemAsync()
    {
        const string refused = "Only a signed-in person who manages roles can import agents.";
        if (!CanEdit) return refused;
        var me = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == _current.UserId);
        if (me == null) return null;
        if (AgentRules.IsAgentName(me.Name)) return refused;
        if ((await _profiles.ForCompanyAsync(_current.CompanyId)).ContainsKey(me.Id)) return refused;
        var role = await _db.Roles.AsNoTracking().Where(r => r.Id == me.RoleId).Select(r => r.Name).FirstOrDefaultAsync();
        return AgentRules.IsAgentRole(role) ? refused : null;
    }

    [HttpPost("import")]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<IActionResult> Import([FromBody] ImportPayload p)
    {
        if (await ImporterProblemAsync() is { } no) return StatusCode(403, new { message = no });
        if (p.Bots is not { Count: > 0 and <= 500 }) return Bad("Send between 1 and 500 bots.");
        if (p.Bots.Any(b => string.IsNullOrWhiteSpace(b.Bot) || b.Bot.Length > 100) || p.Bots.Select(b => b.Bot).Distinct().Count() != p.Bots.Count)
            return Bad("Every bot needs its own id (up to 100 characters).");
        var responsible = p.ResponsibleUserId ?? _current.UserId;
        if (await ResponsibleProblemAsync(responsible) is { } personProblem) return Bad(personProblem);
        await WriteGate.WaitAsync();
        try { return await ImportInTurnAsync(p, responsible); }
        finally { WriteGate.Release(); }
    }

    private async Task<IActionResult> ImportInTurnAsync(ImportPayload p, long responsible)
    {
        var co = _current.CompanyId;
        var rows = AgentOrgFiles.Rows(p.Org, p.Bots!.Select(b => (b.Bot, b.Name ?? b.Bot)).ToList());
        var profiles = await _profiles.ForCompanyAsync(co);
        var accounts = await _db.Users.Where(u => u.CompanyId == co && u.Kind == "service" && u.Status != "deleted").ToListAsync();
        var departments = (await DepartmentNamesAsync()).ToDictionary(d => d.Value, d => d.Key, StringComparer.OrdinalIgnoreCase);
        var ownRoles = _hiring == null ? new List<CatalogRole>() : await _hiring.RolesAsync(co);
        var plan = new List<Planned>();
        var newRoles = new Dictionary<string, CatalogRole>();
        var matched = new HashSet<AgentOrgFiles.Row>();
        var ambiguous = new SortedSet<string>();
        foreach (var dup in p.Bots!.GroupBy(b => b.Bot).Where(g => g.Count() > 1)) ambiguous.Add($"{dup.Key} is listed {dup.Count()} times.");
        foreach (var bot in p.Bots!)
        {
            var planned = Plan(bot, rows, p.Routing, matched);
            var held = profiles.Values.FirstOrDefault(x => x.ExternalId == bot.Bot);
            planned.User = accounts.FirstOrDefault(u => u.Id == held?.UserId);
            if (planned.User == null)
            {
                // a name match is used only when it is unambiguous and the account is not already another bot's
                var byName = accounts.Where(u => u.Name == planned.Name).ToList();
                if (byName.Count > 1) ambiguous.Add($"{bot.Bot}: {byName.Count} agent accounts are named \"{planned.Name}\".");
                else if (byName.Count == 1)
                {
                    var other = profiles.GetValueOrDefault(byName[0].Id)?.ExternalId;
                    if (other != null && other != bot.Bot) ambiguous.Add($"{bot.Bot}: \"{planned.Name}\" is already linked to {other}.");
                    else planned.User = byName[0];
                }
            }
            var key = AgentCatalog.KeyOf(planned.Want.Title);
            var catalog = AgentCatalog.BuiltIn.FirstOrDefault(r => r.Key == key) ?? ownRoles.FirstOrDefault(r => r.Key == key);
            if (catalog == null && key.Length > 0)
                newRoles.TryAdd(key, new CatalogRole
                {
                    Key = key, Title = planned.Want.Title, Department = planned.Department, Team = planned.Team, DailyBudgetUsd = 5,
                    Skills = planned.Want.Skills!, Charter = planned.Want.Charter ?? "",
                });
            planned.Want.CatalogKey = key;
            planned.Want.DailyBudgetUsd = catalog?.DailyBudgetUsd ?? newRoles.GetValueOrDefault(key)?.DailyBudgetUsd;
            plan.Add(planned);
        }

        // every check comes before the first write: an import is refused as a whole
        foreach (var same in plan.Where(x => x.User != null).GroupBy(x => x.User!.Id).Where(g => g.Count() > 1))
            ambiguous.Add($"{string.Join(", ", same.Select(x => x.Bot.Bot))} would all attach to the same agent account.");
        if (ambiguous.Count > 0) return Conflict(new { message = "Some bots can't be matched safely: " + string.Join(" ", ambiguous) + " Nothing was changed." });
        var missing = new SortedSet<string>();
        foreach (var team in plan.Select(x => x.Team).Distinct(StringComparer.OrdinalIgnoreCase))
            if ((await TeamRoleAsync(team, create: false)).Problem is { } problem) missing.Add(problem);
        foreach (var x in plan.Where(x => x.User != null))
        {
            var lacking = DirectoryGuard.Missing(User, await HeldAsync(x.User!.Id));
            if (lacking.Count > 0) missing.Add($"{x.Name} holds permissions you don't have ({string.Join(", ", lacking.Take(8))}).");
        }
        if (missing.Count > 0) return StatusCode(403, new { message = string.Join(" ", missing) });
        foreach (var x in plan)
            if (FieldProblem(AgentRules.Split(x.Name).ShortName, null, null, null, null) is { } invalid) return Bad($"{x.Bot.Bot}: {invalid}");

        var counted = accounts.Where(u => AgentRules.IsAgentName(u.Name)).Select(u => u.Id).ToHashSet();
        var added = plan.Count(x => x.User == null || !counted.Contains(x.User.Id));
        var limit = (await LimitsAsync()).AgentLimit;
        var over = limit is int l ? Math.Max(0, await CountedAgentsAsync() + added - l) : 0;
        if (added == 0) over = 0;
        if (over > 0 && !p.DryRun) return Conflict(new { message = $"This import would exceed the agent limit of {limit} by {over}. Nothing was changed.", overLimitBy = over });

        foreach (var x in plan)
        {
            var existing = x.User == null ? null : profiles.GetValueOrDefault(x.User.Id);
            x.Action = x.User == null ? "create" : existing?.ExternalId == null ? "attach" : "update";
            x.Want.DepartmentId = departments.GetValueOrDefault(x.Department);
        }
        var unmatched = rows.Where(r => r.Bots.Count == 0 && !matched.Contains(r)).Select(r => r.Text).ToList();
        var missingBots = profiles.Values.Where(x => x.ExternalId != null && accounts.Any(a => a.Id == x.UserId) && p.Bots!.All(b => b.Bot != x.ExternalId))
            .Select(x => x.ExternalId!).ToList();

        if (!p.DryRun)
        {
            await DepartmentsAsync(plan, departments);
            if (_hiring != null) foreach (var role in newRoles.Values) await _hiring.SaveRoleAsync(co, role);
        }

        // the factory's manager first, so everyone else can report to it
        var lead = plan.FirstOrDefault(x => x.Bot.Bot == "manager");
        foreach (var x in plan.OrderBy(x => x == lead ? 0 : 1))
        {
            var stored = x.User == null ? null : profiles.GetValueOrDefault(x.User.Id);
            var profile = stored?.Copy() ?? new AgentProfileDoc { CompanyId = co, ExternalId = x.Bot.Bot };
            x.Want.ManagerId = x == lead ? null : lead?.User?.Id;
            if (x.User?.Status == AgentRules.Retired) { x.Action = "skipped, retired"; continue; }
            // the budget comes from the catalog role only when the agent is created or its role changes: editing or
            // removing a company role never changes agents already hired
            if (profile.Imported.TryGetValue("budget", out var hiredBudget) && profile.Imported.TryGetValue("catalog role", out var lastRole)
                && lastRole == JsonSerializer.Serialize(x.Want.CatalogKey))
                Imported.First(f => f.Name == "budget").Set(x.Want, hiredBudget);
            foreach (var (field, get, set) in Imported)
            {
                var want = get(x.Want);
                var current = get(profile);
                var had = profile.Imported.TryGetValue(field, out var last);
                // a value the import never wrote (an agent set up in the product, before its first import) is the admin's
                var edited = had ? current != last : stored != null && !IsBlank(current);
                if (!edited && current != want) { set(profile, want); x.Changes.Add(field); }
                else if (edited && current != want) x.Conflicts.Add($"{field}: kept the value edited here");
                if (!had || last != want) profile.Imported[field] = want;
            }
            var rename = x.User != null && x.User.Name != x.Name
                && (!profile.Imported.TryGetValue("name", out var lastName) || lastName == x.User.Name);
            if (x.User != null && x.User.Name != x.Name && !rename) x.Conflicts.Add("name: kept the value edited here");
            if (rename) x.Changes.Add("name");
            profile.Imported["name"] = x.Name;
            // an account keeps the role it has: only one without a role gets the team role, and the plan says which
            var giveRole = false;
            if (x.Action == "attach")
            {
                var held = await _db.Roles.AsNoTracking().Where(r => r.Id == x.User!.RoleId).Select(r => r.Name).FirstOrDefaultAsync();
                giveRole = held == null;
                if (giveRole) x.Changes.Add("role");
                else if (!string.Equals(held, AgentRules.RolePrefix + x.Team, StringComparison.OrdinalIgnoreCase))
                    x.Conflicts.Add($"role: kept \"{held}\"");
            }
            if (x.Action == "update" && x.Changes.Count == 0) x.Action = "unchanged";
            if (p.DryRun || x.Action == "unchanged") continue;

            if (x.User == null)
            {
                var (roleId, _) = await TeamRoleAsync(x.Team, create: true);
                var created = await _sp.CreateAsync(co, x.Name, null, roleId, _current.UserId);
                created.Principal.OwnerUserId = responsible;
                x.User = created.User;
            }
            else
            {
                if (giveRole) x.User.RoleId = (await TeamRoleAsync(x.Team, create: true)).RoleId;
                var principal = await _db.ServicePrincipals.FirstOrDefaultAsync(s => s.UserId == x.User.Id && s.CompanyId == co);
                if (principal != null) principal.OwnerUserId ??= responsible;
                if (rename) x.User.Name = x.Name;
            }
            await _db.SaveChangesAsync();
            profile.UserId = x.User.Id;
            profile.ExternalId = x.Bot.Bot;
            await _profiles.SaveAsync(profile);
            if (!string.IsNullOrEmpty(x.Bot.Avatar) && string.IsNullOrEmpty(x.User.Image))
                await AvatarStore.SetAsync(_db, _blob, x.User, x.Bot.Avatar, BlobContainer);
            ValuePulse.Backend.API.Configuration.CurrentPrincipalCache.Invalidate(x.User.Id);
            await AuditAsync(x.User.Id, "agent.import", $"{x.Bot.Bot}: {x.Action}");
        }

        return Ok(new
        {
            dryRun = p.DryRun,
            changes = plan.Count(x => x.Action is "create" or "attach" or "update"),
            newAccounts = plan.Count(x => x.Action == "create"),
            overLimitBy = over,
            agents = plan.Select(x => new { bot = x.Bot.Bot, name = x.Name, action = x.Action, changed = x.Changes, conflicts = x.Conflicts }),
            unmatchedRows = unmatched,
            missingFromFiles = missingBots,
        });
    }

    private async Task DepartmentsAsync(List<Planned> plan, Dictionary<string, string> departments)
    {
        var wanted = plan.Select(x => x.Department).Where(d => !departments.ContainsKey(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var company = wanted.Count == 0 ? null : await _db.Companies.FirstOrDefaultAsync(c => c.Id == _current.CompanyId);
        if (company == null) return;
        var list = (company.Departments ?? new()).ToList();
        foreach (var name in wanted)
        {
            var department = new Department { Id = Guid.NewGuid().ToString(), Name = name };
            list.Add(department);
            departments[name] = department.Id;
        }
        company.Departments = list;
        await _db.SaveChangesAsync();
        foreach (var x in plan) x.Want.DepartmentId = departments.GetValueOrDefault(x.Department);
    }

    /// <summary>What the files say about one bot.</summary>
    private static Planned Plan(ImportBot bot, List<AgentOrgFiles.Row> all, JsonElement? routing, HashSet<AgentOrgFiles.Row> matched)
    {
        var rows = all.Where(r => r.Bots.Contains(bot.Bot)).ToList();
        var shortName = string.IsNullOrWhiteSpace(bot.Name) ? bot.Bot : bot.Name.Trim();
        var title = (bot.Title ?? "").Trim();
        var seniority = AgentCatalog.Seniorities.FirstOrDefault(s => title.StartsWith(s, StringComparison.OrdinalIgnoreCase)) ?? "Senior";
        var team = (bot.Role ?? "").Replace(AgentRules.RolePrefix, "", StringComparison.OrdinalIgnoreCase).Trim();
        if (team.Length is 0 or > 40) team = "Operations";
        string Joined(string header) => string.Join("\n", rows.Select(r => r.Cell(header)).Where(v => !string.IsNullOrWhiteSpace(v)));
        var department = rows.Select(r => r.Cell("dep")).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? team;
        // a row about a whole department (Dept, Responsible for, Can, Cannot) applies to each of its bots; one that
        // names an actor in its Bot column is about that actor only, and is reported as unmatched when no bot has the name
        var shared = all.Where(r => r.Bots.Count == 0 && string.IsNullOrEmpty(r.Cell("bot")?.Trim(' ', '-', '—', '–'))
            &&string.Equals(r.Cell("dep")?.Split('(')[0].Trim(), department.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        matched.UnionWith(shared);
        rows.AddRange(shared);
        var expertise = AgentOrgFiles.Items(Joined("expert"));
        var owns = Joined("owns");
        var side = new List<AgentSideRole>();
        var triggers = new List<string>();
        foreach (var row in rows.Where(r => r.Cell("starts work from") != null))
        {
            var from = row.Cell("starts work from")!;
            triggers.Add(from);
            if (row.Cells.Values.FirstOrDefault(v => v.TrimStart().StartsWith('+')) is { } extra)
                side.Add(new AgentSideRole(extra.TrimStart('+', ' '), row.Cell("work") ?? "", from));
        }
        var platform = Texts(bot.PlatformWork).Concat(rows.Select(r => r.Cell("works on the platform")).OfType<string>()).Distinct().ToList();
        var level = seniority is "Principal" or "Distinguished" ? "Expert" : "Strong";
        var skills = new AgentSkillProfile
        {
            Seniority = seniority,
            Expertise = expertise,
            Skills = expertise.Concat(AgentOrgFiles.Items(owns)).Distinct(StringComparer.OrdinalIgnoreCase).Select(n => new AgentSkill(n, level)).ToList(),
            Owns = owns,
            Areas = AgentOrgFiles.Areas(routing, bot.Bot),
            AlsoResponsibleFor = side,
            Limits = new AgentLimitsText
            {
                ResponsibleFor = Joined("responsible for"),
                Can = AgentOrgFiles.Items(Cells(rows, "Can")),
                Cannot = AgentOrgFiles.Items(Cells(rows, "Cannot")),
            },
        };
        // no loss: every source row and the profile file are kept word for word
        var source = new Dictionary<string, string>();
        if (rows.Count > 0) source["ORG.md"] = string.Join("\n", rows.Select(r => string.Join(" | ", r.Cells.Select(c => $"{c.Key}: {c.Value}"))));
        if (!string.IsNullOrEmpty(bot.ProfileJson)) source["profile.json"] = bot.ProfileJson;
        if (!string.IsNullOrEmpty(bot.Kind)) source["kind"] = bot.Kind;
        var name = string.IsNullOrWhiteSpace(bot.DisplayName) || !AgentRules.IsAgentName(bot.DisplayName)
            ? AgentRules.Compose(shortName, title) : bot.DisplayName.Trim();
        return new Planned
        {
            Bot = bot, Name = name, Team = team, Department = department.Trim(),
            Want = new AgentProfileDoc
            {
                Title = title, Skills = skills, Charter = bot.Charter, Triggers = triggers,
                PlatformWork = platform.Count == 0 ? null : string.Join("\n", platform),
                TrendTopics = Texts(bot.TrendTopics).Concat(AgentOrgFiles.Items(Joined("follows"))).Distinct().ToList(),
                TrendSources = Texts(bot.TrendSources), Source = source,
            },
        };
    }

    // exact header match: "Can" must not pick up "Cannot"
    private static string Cells(List<AgentOrgFiles.Row> rows, string header) =>
        string.Join("; ", rows.SelectMany(r => r.Cells.Where(c => c.Key.Equals(header, StringComparison.OrdinalIgnoreCase)).Select(c => c.Value)));
}
