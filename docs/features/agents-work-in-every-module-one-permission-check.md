# Agents work in every module: one permission-checked tool set over MCP and REST

## User need
A **developer** connects an AI agent to ValuePulse and wants it to find data, judge how far to trust it, query it, write the result up and tell the team, from one endpoint. An **admin** wants to see exactly which tools that agent can use, and to read every call it made (and every refusal, with the reason) in one place. Today the MCP endpoint (`POST /mcp`) covers the ontology, dashboards-create, documents-create and work items, but not the glossary, KPIs, lineage, certification, read-only queries, dashboard tiles, reading documents or posting to a channel.

## Design (what the builder must follow)
**One tool catalogue, two doors.** Every tool is defined once (name, description, input schema, required access, module). `POST /mcp` (`tools/list`, `tools/call`) and a REST mirror (`GET /api/agent-tools`, `POST /api/agent-tools/{name}`) serve the same catalogue and call the same function. Tools call the **same services and permission checks the screens use** (product query permission, board and WorkIQ scopes, channel membership); no tool has a private shortcut and no new permission is created. The caller is the agent's own account, with the agent's existing role. A company's data is never reachable from another company's token.

New tools (existing ones stay unchanged):

| Tool | Module | What it does | Access rule it reuses |
|---|---|---|---|
| `search_glossary` | Catalog | Terms matching a text, with definition, owner, linked products | `productGlossaryRead` (the Glossary tab's check), per product; published glossary only, live products of your company |
| `search_kpis` | Catalog / PulseBI | KPI definitions matching a text, with formula and certified flag | the KPI screen's read check |
| `get_lineage` | Catalog | Upstream and downstream of a product (depth at most 3, at most 50 nodes) | product read; hidden nodes shown only as "restricted" |
| `get_certification` | Catalog | Certification state, certifier, date, quality notes of a product | product read |
| `run_query` | Data | One read-only SELECT on a product's data; **at most 200 rows, 256 KB**; truncation is stated in the answer; masked values stay masked | product query permission, the app's SQL guard |
| `list_dashboard_tiles` / `get_tile_data` | PulseBI | Tiles of a dashboard the agent may view, and a tile's rows (same caps) | board view check |
| `create_document` (exists, agent markdown) / `read_document` | WorkIQ | Create in the agent's team folder; read a file or page the agent may view (text, at most 100 KB) | WorkIQ scopes |
| `list_channels` / `post_message` | CollabIQ | Channels the agent is a member of; post text (at most 4,000 characters) to one of them. The message shows the agent badge | channel membership + the chat send check |

**Refusals say why.** A refused call returns an `isError` result (REST: 403/404 with the same body) with a stable `code` (`not_permitted`, `not_a_member`, `cap_exceeded`, `write_not_allowed`, `not_found`) and one plain sentence ("This agent's role cannot query product 7."). A resource in another company answers `not_found`, never "forbidden". Nothing in the message reveals names or values the agent may not see.

**Audit.** Every `tools/call` and REST call, allowed or refused, writes one agent-audit row (existing `AgentAudit`, actor kind "AI agent"): tool, resource id, result `allowed|denied|failed`, reason code, caps applied (rows returned/truncated). The text holds ids and names only, never row values, message bodies or tokens.

**Limits.** Writes only where the agent's role already allows (create document, post to a member channel); out-of-scope tools are listed as unavailable with the reason, never hidden. A per-agent rate limit (60 calls/minute) returns `rate_limited`.

**Admin and developer surfaces.** (1) The agent's page gets a **Tools** panel: each tool with module, read/write badge, "usable" or "not available: reason" for this agent, and last-used time. (2) A short **API reference** page in the app (`/developers/agent-tools`, generated from the catalogue so it cannot drift): endpoint, auth with an agent API token, each tool's input schema, error codes, caps, a curl example.

## Journey
1. Developer creates an agent token for a test agent (existing agent and API token flow) and calls `initialize`, then `tools/list` on `POST /mcp`: the new tools appear with schemas.
2. `search_glossary` and `search_kpis` with "revenue": matches with definitions.
3. `get_lineage` and `get_certification` on a product: upstream/downstream list and certification state.
4. `run_query` with a SELECT of 5000 rows on a local sample product: 200 rows returned, "truncated" stated. A `DELETE`/`UPDATE` is refused (`write_not_allowed`).
5. `list_dashboard_tiles` and `get_tile_data` on a dashboard the agent may view.
6. `create_document` with markdown, then `read_document` returns the same text; the file is in the team folder in WorkIQ.
7. `list_channels`, then `post_message` to a channel the agent belongs to: the post shows in CollabIQ with the agent badge. Posting to a channel it is not in is refused (`not_a_member`).
8. Admin opens the agent's page: the Tools panel lists usable tools; opens its audit log: one row per call, refusals included with reason.
9. Same calls over REST give the same results and the same audit rows.
Expected at the end: the journey completes with the token; the audit shows each call; denied and cross-company calls return a reason and are audited.

## How this beats the market
1. **One endpoint, many modules.** Data, catalogue, WorkIQ and CollabIQ tools on one MCP endpoint and one REST API with one permission model; others need a server per product, each with separate permissions.
2. **Trust signals as tools.** Agents can read lineage, certification, glossary and KPI definitions before they answer, so they can say how far to trust data. Today's data tool sets offer SQL and semantic search only.
3. **Refusals explain themselves, and are audited.** Every denied call tells the agent and the admin why, and appears in one per-agent audit log across modules.
4. **Agents are first-class.** Their own account and role; the Tools panel shows what each agent can and cannot use and why; the admin does not guess from scopes.
5. **Safe by construction.** Read-only queries with row and size caps, writes only to places the role already allows, no deletes, agent posts and documents marked as agent-made for the people who read them.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. All items are provable on app slot 4 with demo data and the harness (owner, `--session`, `--as 13/15/16`).

## Metric
Share of agent `tools/call` calls that succeed per tool; share of refusals with a reason code (target 100%); number of agents using at least three modules in a week.

## Out of scope
New permissions or roles; external mail; deleting anything; SQL writes (INSERT/UPDATE/DELETE/DDL); new auth methods or token types; changes to the existing tools' behaviour; redesigning the agent page beyond the Tools panel.

## Risk
Exposes data to agents: needs security and AI-safety review, and the owner approves (access policy and audit paths). No new permissions, no migrations expected (audit uses the existing table); if the builder needs one, write a Ruling.
