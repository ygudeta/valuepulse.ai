# Audit data access requests

## User need
A security or compliance admin reviewing the Audit log needs to see who asked for, withdrew, approved or rejected access to a data product, and when. Today only the grants that come out of a request (`grant.create`, `grant.expire`, `grant.revoke`) appear. The request itself is invisible, so the log cannot show who asked, who decided, or what was said.

## Observed bug (reproduction)
- `GET /audit/log/facets` lists `grant.create`, `grant.expire` and `grant.revoke`. It lists no `request.*` action, although 43 data access requests exist.
- `Services/ResourceGrants/DataAccessRequests.cs` does not use `AccessEventLog`. `CreateAsync`, `WithdrawAsync`, `ApproveAsync` and `RejectAsync` save the workflow row and write no audit event.

## Journey (reproduces the bug)
1. As user A (without read access to a test product), `POST` a data access request for `factory-test` product P with a justification of at least 10 characters. This is `DataAccessRequests.CreateAsync`.
2. As user A, create a second request on another test product and withdraw it (`WithdrawAsync`).
3. As user B (approver or product owner), approve the first request with an end date (`ApproveAsync`). Create a third request as user A and reject it with a note (`RejectAsync`).
4. As an admin, open the Audit tab (`AuditTrail.tsx`), or call `GET /audit/log` and `GET /audit/log/facets`, filtered to the product.
5. Before the fix: only `grant.create` for the approval is shown. There are no request events, and the facets have no `request.*` action.
6. Expected after the fix: each step 1-3 has its own row, with the actor, the time and the product. Facets list `request.create`, `request.withdraw`, `request.approve` and `request.reject`. The Audit tab shows plain-language labels for them.

## What changes
Each request lifecycle event is written to the access event log, after the change is saved, with `resourceKind` = `product`, `resourceId` = the product id, `userId` = the acting user, `allowed` = true, `via` = `"change"` and `collapse` = false (so repeated requests are never merged).

| Action | Actor | Detail |
|---|---|---|
| `request.create` | requester | `request #<id>: <days> days · <justification, trimmed>` |
| `request.withdraw` | requester | `request #<id>` |
| `request.approve` | approver | `request #<id>`, the resulting grant id (as `grantId`) and the access end date |
| `request.reject` | decider | `request #<id>` and the rejection note |

- Detail text is limited to 512 characters (`AccessEventLog` already truncates it).
- `AuditTrail.tsx` gets labels for the four actions ("Requested access", "Withdrew request", "Approved request", "Rejected request"), next to the existing `grant.*` labels.
- A failed audit write must never fail or roll back the request action (`AccessEventLog` already swallows and logs errors).
- Only events for requests that actually succeed are written. A rejected call (400, 403, 404, 409) writes no event.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1-A4: create, withdraw, approve and reject each write one event with the right actor, product and detail. Approve records the grant id and end date, and reject records the note.
- A5: repeated requests are not collapsed into one event.
- A6: each event carries a time and shows in `GET /audit/log` with the actor.
- A7: `GET /audit/log/facets` lists the four new actions.
- A8: the Audit tab shows readable labels for them.
- A9: failed or invalid request actions write no event.
- A10: an audit write failure does not break the request action.
- A11: existing grant audit events (`grant.create`, `grant.expire`, `grant.revoke`) and request behaviour are unchanged.
- A12: the existing tests pass, and new tests cover A1-A5, A9 and A10.

## Metric
The number of `request.*` events in the audit log matches the number of request lifecycle actions taken. For example, the 43 existing requests produce events from now on, and every new request shows its create event plus one decision or withdrawal event.

## Out of scope
- Backfilling events for the 43 existing requests (history is not reconstructed).
- Auditing other request views (listing, state checks) or the email notifications.
- Changing grant audit events, retention, the audit UI layout, or the request workflow itself.
- Auditing domain or department changes in the same file.

## Risk
No auth, access policy, secret, setting, migration, CI or delete path is changed. The change only adds audit rows and UI labels. It touches access-request code, so a normal review applies. Owner approval is not required by the risk rules.
