# Thread deletes by people are recorded in the audit log

## User need
An administrator needs to answer "who deleted this conversation, and when?" and "did anyone try to delete one that wasn't theirs?". Today only an AI agent's delete leaves a record; a person's delete leaves none.

## Journey (reproduces the bug)
1. As the owner, ask PulseIQ three questions so three new threads exist (`factory-test ...`).
2. Operations › Threads (`/threads`): delete one from its row menu (`DELETE /threads/{id}`, or the bulk route if the menu sends it: see step 3).
3. On the same page select the other two and press delete (`DELETE /threads`).
4. Open Access management › Audit log (`/access`, Audit section) and search for a deleted thread's id.

Today: no row. Expected: one row per thread, showing who, when, channel, "Deleted", the thread id and Allowed.

Note: the row menu on the Threads page opens the same delete dialog with the `/threads` collection path, so it may call the bulk route with one id. The single route `DELETE /threads/{id}` must also be proven directly (REST).

## Behaviour
| Case | Rows written |
|---|---|
| Person deletes one thread | 1, allowed, action `threads.Delete` |
| Person bulk deletes N distinct threads | N, allowed, action `threads.DeleteMany` |
| Person refused (another person's or another company's thread, or unknown id) | single: 1 denied. Bulk: 1 denied per distinct chosen id, including the person's own; nothing deleted |
| Request with no usable ids (400) | none |
| Deletion itself throws | never an "allowed" row; "failed" rows if any are written; the error reaches the caller as before |
| Writing the audit row fails | the delete behaves exactly as without auditing (logged, not passed on) |
| AI agent deletes | unchanged: exactly one row per thread, from the existing agent audit |

Row contents: company = the **caller's** company, the signed-in user, time, resource kind `pulseiq`, thread id, outcome (`via` = `delete` or `denied`), channel/IP as for every access event. **No detail text**: never the title, description or content. The same action names and kind as the agent audit, so both read alike.

Constraints: reuse the access-event table and `AccessEventLog` writer; no new table, no migration. Rows are never collapsed (`collapse: false`): two refused tries are two rows. The controller's new dependency must be optional or resolved per request, because existing tests construct `ThreadsController` with four arguments and may not be edited.

## Rulings
- Ruling: an unknown id counts as "denied" · the ticket asks for allowed or denied, and a refused bulk delete must say denied · cost if wrong: a mistyped id reads as a refusal.
- Ruling: non-agent integration accounts are recorded too (shown as integration) · they have no record today either · cost if wrong: a few extra rows.

## How this beats the market
Market research file (`.factory/intel-*-market.md`) was not available for this ticket, so these are not compared against other products.
- Refused attempts are recorded, not only successful deletes.
- A bulk delete is itemised: one row per thread.
- People and AI agents appear in one log with the same wording.
- The record holds no title or content.

## Acceptance criteria
See `.factory/acceptance.json` (A1-A9).

## Metric
Every thread delete request that names ids leaves as many audit rows as distinct ids.

## Out of scope
Auditing thread create, rename, share or view; restoring deleted threads; changing who may delete; showing thread titles in the log; backfilling past deletes; changes to the audit screen.

## Risk
Touches audit logging (who-did-what records): security review needed. No auth rule, access policy, migration, settings or CI change. Delete behaviour and status codes stay the same.
