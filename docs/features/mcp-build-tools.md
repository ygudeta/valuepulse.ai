# MCP build tools: create dashboards, documents and scenarios, with approval

## User need
A person or integration who connects an outside AI client (through the ValuePulse MCP server at `POST /mcp`) can today read and ask, but cannot create anything. They want the client to build a PulseBI dashboard, a WorkIQ document and a DecisionIQ scenario for them, as themselves, with their normal permissions, and with the owner staying in control of anything that is shared or published.

## Design (what the builder must follow)
Four new tools in `OntologyMcpController` (`tools/list` documents each with a description and a JSON input schema, including `required`, enum values and limits):

| Tool | What it does | Needs approval? |
|---|---|---|
| `create_dashboard` | Creates a PulseBI dashboard owned by the caller, from a `question` (answered with the same engine as `ask`; its result visuals become widgets) or from a `widgets` list (title, SQL or chart settings as `from-answer` takes them). Returns `{ id, name, url, widgets, status: "created" }`. Private to the caller (general access `restricted`). | No for a private dashboard. Yes if `share` is `view` or `ai`: the dashboard is still created private and a pending item is returned. |
| `create_document` | Creates a WorkIQ file (`docx`, `xlsx` or `pptx`) in the caller's own WorkIQ drive (`PulseIQ/...` folder) from an `answer` (the text, table or ask result the client passes in) and a `title`. Returns `{ id, name, url, status: "created" }`. | No for the caller's own drive. Yes if `share_with` is given (a person, group or company): the file is created private and a pending item is returned. |
| `create_scenario` | Saves a DecisionIQ scenario on a product (`template`, `name`, `description`, `parameters`), the same as the app's save. Returns its `key`. | No (a draft, only the caller sees it). Sharing or publishing stays a separate, approved step (see below). |
| `run_scenario` (exists) | Unchanged. New: `publish` is not an input; publishing a run is not possible through MCP. | n/a |

Approval: any tool input that would share or publish returns `{ status: "pending", approvalId, url, message }`, performs **none** of the sharing, and creates a pending item that the owner (the dashboard/file/scenario owner, or the product owner for publishing) sees in the app and approves or rejects. Approving applies exactly the recorded change, and only if the item is unchanged and not expired. Rejecting or expiry (7 days) applies nothing. The approver must not be the MCP caller's token acting alone: approval happens in the app session of a person with permission to share that resource.

Identity and permissions: every tool runs as the signed-in user or integration of the token, through the same permission checks as the app (`HasProductPermissionAsync` with `productQuery` for data, the board and WorkIQ create scopes, the DecisionIQ `RequireAsync` check). Masked or owners-only values stay masked in anything created. A call without permission returns an `isError` result with a plain message and creates nothing.

Audit: each call is already logged as `mcp.<tool>`. In addition every created or pending item writes an audit entry (`mcp.create_dashboard.created`, `mcp.create_document.created`, `mcp.create_scenario.created`, `*.pending`, `*.approved`, `*.rejected`) naming the user, the new item's id and the product. The audit text carries ids and names only, never the answer text, row values or tokens.

## Journey
1. Create a token for the test integration (existing API token flow) and, with curl, send `initialize`, then `tools/list`: the response lists `create_dashboard`, `create_document`, `create_scenario` with input schemas.
2. `tools/call list_products`, pick the airline product (`factory-test` tenant).
3. `tools/call create_dashboard` with `{ product_id, name: "factory-test airline delays", question: "Which airports have the most delayed flights?" }`. Expected: `status: "created"`, an `id` and a `url`.
4. Open the `url` in the app: the dashboard opens with at least one widget showing data, owned by the caller, access restricted.
5. `tools/call ask` on the airline product, then `tools/call create_document` with `{ title, format: "docx", answer }` using that answer. Expected: `status: "created"`, `id`, `url`; the file shows in the caller's WorkIQ My files under PulseIQ / Documents with the answer's text.
6. `tools/call create_dashboard` again with `share: "view"`. Expected: `status: "pending"` and an `approvalId`; the dashboard is not visible to others.
7. In the app, as the owner, open the pending item and approve it: the dashboard's general access becomes `view`.
8. Open the audit log (admin Access events): entries for `mcp.create_dashboard`, `mcp.create_document`, the pending and the approved events appear, each with user and item id.
Expected at the end: both items open in the app, the shared one only after approval, and all steps are in the audit log.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.

## Metric
Share of MCP `tools/call` calls that are build tools and succeed (created or pending, not error); number of pending items approved vs rejected per week. A healthy sign: created items that the user opens in the app within a day.

## Out of scope
- Editing or deleting existing dashboards, documents or scenarios through MCP.
- Publishing a DecisionIQ run (writing results back to a system) through MCP; this stays app-only.
- New auth methods, new token types or changes to token scopes; existing tokens and scopes are reused.
- Redesigning dashboard, WorkIQ or DecisionIQ screens; the pending-approval view reuses the app's existing approvals look as far as it exists.
- Document formats other than docx, xlsx, pptx; saving to Google Drive or SharePoint.

## Risk
Touches access policy (sharing a dashboard or file, approval flow) and the audit log: owner approval needed. A new table for pending items would be a database migration: owner approval. No secrets, no CI or deployment changes. Builders must not edit existing tests or migrations without a Ruling.
