# Explorer delete requires permission

## User need
A workspace member who saves queries in Explorer needs to know that other members cannot delete their queries unless they own them or have been given permission. An admin needs deletes to leave an audit trail.

## Journey
Reproduces the bug (before the fix):
1. As user 1 (test tenant, role without delete rights over others' queries), save a query named `factory-test delete-guard`. Note its id.
2. As user 2 in the same company, who does not own that query and has no query permission on it, call `DELETE /explorer` with body `{"queries": ["<id>"]}`.
3. Observed today: `204 No Content`, and the query is gone for user 1. `ExplorerController.Delete` filters only by `CompanyId` and calls `RemoveRange`; there is no ownership or permission check, unlike `SaveGrid` and `GetGrid`, which call `HasExplorerPermissionAsync`.

Expected after the fix:
1. Same setup. User 2 calls `DELETE /explorer` for user 1's query: `403 Forbidden`, query still exists.
2. User 1 (owner) deletes it: `204 No Content`, query gone, an `explorer.delete` audit event is written.
3. Bulk delete mixing deletable and non-deletable ids: only permitted ids are deleted; the response is a partial result `{ deleted: [...], failed: [...] }`. If no id was deletable: `403`.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A non-owner without permission gets 403 and the query remains.
- The owner can still delete their own query.
- A user holding the delete permission (admin through the permission evaluator) can still delete others' queries.
- Bulk delete with a mix deletes only permitted ids and reports the rest in `failed`.
- Ids from another company are never deleted and never revealed (treated as failed/not found, same as before).
- Empty or invalid id lists still return 400 as today.
- Each successful delete writes an `explorer.delete` audit event.
- Nearby behaviour unchanged: `SaveGrid`, `GetGrid` and the other Explorer endpoints behave as before.
- An integration test covers the second-user 403 case.

## Metric
Zero deletions of a query by a user who neither owns it nor holds the permission (audit events `explorer.delete` all show an owner or permitted actor); number of 403s on `DELETE /explorer` is visible in logs.

## Out of scope
- `BiController.DeleteBoards` has the same gap (BiController.cs ~1306-1340). Tracked as a separate ticket to keep the PR small (rule 14); not changed here.
- Introducing a new `queryDelete` permission key and seeding it. This fix reuses the existing `querySave` permission (the same check Update uses) plus ownership. A dedicated key can follow.
- UI changes (the existing delete button stays as is; it will show the existing error handling on 403).
- Soft delete or undo.

## Risk
Touches access policy (per-resource permission check on a delete path), so the owner approves the PR. Users who relied on deleting others' queries in bulk lose that; admins still pass through the permission evaluator. No migration, no secrets, no CI change.
