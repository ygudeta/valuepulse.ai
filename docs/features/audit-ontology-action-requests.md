# Audit trail for ontology action requests and decisions

## User need
A workspace admin or auditor reviewing a product's Audit tab (`GET /audit/log?kind=product`) needs to see who asked to change a row through an ontology action, who approved, declined or undid it, and which actions failed. Today only MCP `request_action` and applied write-backs leave a trace, so a request made from the UI or REST API, a pending request, a decline, and a failed apply are invisible.

## Journey
Reproduces the bug (use a `factory-test` product that has an enabled action, e.g. `action.ground-aircraft`, with approval required):
1. As user A: `POST /products/{id}/ontology/actions/action.ground-aircraft/run` with a key, the allowed field values and `reason: "factory-test"`. Response is a pending run.
2. `GET /audit/log?kind=product` (as an admin). **Bug:** no entry for the request.
3. As user B (owner, custodian or named approver): `POST .../runs/{runKey}/approve`, or `.../reject` on a second request. **Bug:** no entry for the decision.
4. Undo an applied run. Run an action that fails to write. **Bug:** nothing recorded for either (undo is only recorded as a write-back row).
5. Run an action with approval not required. **Bug:** only the write-back row exists, no request entry.

Expected at the end: each step above adds an audit event on the product, with the acting user, and none of them breaks the action flow.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- Logging happens inside `OntologyActionService` (not the controller), so REST, UI, MCP and automations are all covered. Events use `AccessEventLog.WriteAsync` with `kind = "product"`, `resourceId = productId`, `userId` = the acting user, `allowed = true`, `collapse = false` (two requests in five minutes must both appear).
- Actions: `action.request` (detail says pending or auto-applied), `action.approve`, `action.reject`, `action.undo`, `action.failed`. An auto-applied request writes `action.request` and, if the write fails, `action.failed`.
- Detail holds the action name, the row key and the **names** of the changed columns, and the run key. It does not hold the new or previous cell values (least data; the run record already holds them for those allowed to see it). Detail is capped by `AccessEventLog` at 512 characters.
- Requests that are refused (validation, 403, 404, 409) are not requests and write no `action.*` event.
- A failure to write the audit event never fails or changes the action (`AccessEventLog` already swallows errors; do not add a throw).
- Existing behaviour is unchanged: run documents, mails, write-back rows, status codes, the MCP `request_action` event.
- Automations: events are recorded with the person who set the automation up as actor, and detail names the automation.

## Metric
Share of ontology action runs (by status change) with a matching `action.*` event on the product's audit log: 100% in the integration test and in the QA re-run of `qa-products-governance` (`al295`, `pg06`).

## Out of scope
- Changing the audit log UI, filters or the Audit tab's facets (new actions show up through existing code; if a facet list is hard-coded, adding the five names to it is in scope).
- Back-filling past requests.
- Removing or changing the MCP controller's `mcp.request_action` event.
- Recording cell values in audit detail.

## Risk
No auth, access policy, secrets, settings, migration, CI or delete paths touched: none. Adds a constructor dependency (`AccessEventLog`) to `OntologyActionService`; existing test constructors need the new argument. Low.
