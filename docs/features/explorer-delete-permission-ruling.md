# Rulings: explorer delete permission (F6), 2026-12-13

## 1. Main is merged

Main was merged by hand (96e1118c). Verdicts and recordings made before the merge do not count for the merged code.

## 2. Agent deletes in the audit log

- **What:** for agents, the audit record of a delete is main's `explorer.Delete` row (actor, query id and name; an id
  that was missing or refused is marked `failed`). `explorer.delete` is not written inside an agent's action. People and
  integrations keep `explorer.delete`.
- **Why:** an `explorer.delete` event would count as the action's own row and replace the named rows. One row per query,
  with its name, and A7 (actor and query id) still holds.
- **Cost if wrong:** a search for `explorer.delete` alone misses agent deletes.
- **Test:** `AgentAuditExplorerDeleteTests` passes the real audit log to the controller.

## 3. Owner decision: unshared queries

A query nobody has shared is open to every role that holds `explorer:querySave`. Seen on a local app slot: a second user
with the business role (which holds that permission) deleted the owner's unshared query (204). The same user got 403 once
the query was shared with someone else only. This matches the spec (same rule as editing a query). If saved queries should
be private until shared, that is a separate change to the access rule.
