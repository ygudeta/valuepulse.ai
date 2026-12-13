# Rulings: explorer delete permission (F6), 2026-12-13

## 1. Main is not merged yet

- **What:** `origin/main` (d70586f1) is not merged into this branch. The builder session is not allowed to run `git merge` or `git fetch`.
- **Why it matters:** main still deletes any query in the company, so the fix is still needed. Verdicts and recordings made before the merge do not count for the merged code.
- **Cost if wrong:** none to users; the branch cannot go to the merge queue until someone with merge rights resolves it.

Only `ExplorerController.Delete` overlaps with main. Two tracked files under `.factory/` (`build.json`, `journey.mjs`) are
removed on main: copy them aside and restore the tracked versions before merging, then copy them back (main ignores `.factory/`).

## 2. How to resolve `ExplorerController.Delete`

Main added per-query targets for the agent audit trail (`AgentActionScope`). Keeping both sides as they are is wrong:
for an agent, the `explorer.delete` event counts as the action's own row, so main's named `explorer.Delete` rows are
never written. Main's test does not pass an audit log to the controller, so it would stay green while the real app lost
the query names.

Keep `idsToDelete = idsToDelete.Distinct().ToList();`, the query for `entities` and the `allowed` loop, then:

```csharp
// the ids are in the body: name each query on an agent's audit trail, before it is gone
foreach (var id in idsToDelete)
{
    var found = entities.FirstOrDefault(e => e.Id == id);
    AgentActionScope.Current?.Target(id.ToString(), found?.Name, found == null ? "failed" : allowed.Contains(found) ? null : "denied");
}

var deleted = allowed.Select(e => e.Id).ToList();
var failed = idsToDelete.Except(deleted).ToList();

if (allowed.Count == 0) return Forbid();

_context.Explorers.RemoveRange(allowed);
await _context.SaveChangesAsync();

// An agent's action already leaves one named row per query (above); an event here would replace those rows.
if (_accessLog != null && AgentActionScope.Current == null)
{
    foreach (var id in deleted)
        await _accessLog.WriteAsync(_currentUser.CompanyId, "explorer", id.ToString(), _currentUser.UserId,
            "explorer.delete", true, "owner_or_permission", collapse: false);
}
```

- **What:** for agents, the audit record of a delete is main's `explorer.Delete` row (actor, query id and name); people and
  integrations keep `explorer.delete`.
- **Why:** one row per query, with its name, and A7 (actor and query id) still holds.
- **Cost if wrong:** a search for `explorer.delete` alone misses agent deletes.
- **Still to do with the merge:** a test where an agent deletes with the audit log passed to the controller, then
  `tools/verify.sh`, review, certify and the after recording at the merged commit.

## 3. Owner decision: unshared queries

A query nobody has shared is open to every role that holds `explorer:querySave`. Seen on a local app slot: a second user
with the business role (which holds that permission) deleted the owner's unshared query (204). The same user got 403 once
the query was shared with someone else only. This matches the spec (same rule as editing a query). If saved queries should
be private until shared, that is a separate change to the access rule.
