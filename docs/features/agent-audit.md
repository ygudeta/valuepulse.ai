# Agent audit: every action an AI agent takes is on the record

Status: awaiting owner approval. Ticket W2.

## User need
An admin of a company where people and AI agents work side by side needs to answer "what did this agent create, change, share, query or send, did it work, and when?" from one place, without reading each module.

An **agent** is an account of kind service whose name ends with `(AI agent)`. It holds an `Agent · …` role and signs in with its own credentials at `/oauth/token`.

## Where we are today
- Recorded: access checks on products, connections and boards, sharing grants, access administration, query runs, PulseIQ questions, MCP tool calls, integration changes. The actor is `user`, `service`, `system` or `support`.
- Not recorded as changes: the controllers for CollabIQ, WorkIQ, wiki, PulseBI, Explorer, products, ontology actions, PulseIQ and Work write no change events of their own (some of their services or permission checks may record part of it; the build must check each).
- Identical events are collapsed to one per 5 minutes, so an agent's second query or message can disappear.
- The Audit log page has no agent filter, and an agent has no activity view.

## How this beats the market
1. **One trail for the whole workspace**: chat, meetings, files, wiki, boards, queries, answers, MCP tools, products and ontology actions, with the same columns on every row.
2. **Refused and failed attempts are events too**, shown as Denied or Failed and filterable.
3. **A plain-language timeline on each agent** ("Posted a message in #ai-factory"), from the same data as the Audit log.
4. **Nothing slips through quietly**: an automated test fails the build when a write route an agent can reach records no event.
5. **Least data**: events hold names and references, never message text, file contents, query text or secrets.

## Design

### What is recorded
Every create, change, delete, share, query, message and tool call made by an agent, in every module. Each event has:

| Column | Meaning |
|---|---|
| Who | the agent's name |
| Actor kind | Person, Agent, Integration, System or ValuePulse support |
| What | plain-language action, with the technical action key underneath |
| Resource | kind and name (channel, meeting, file, wiki page, board, connection, chat, tool, product, ontology action) |
| Result | Success, Denied (refused by permissions) or Failed (error or invalid request) |
| When | time, shown in the viewer's time zone |

Rules:
- Actor kind is set by the server when the event is written, from the account's kind and name. A later rename does not rewrite history. Integrations without the suffix show as Integration.
- Agent events are never collapsed: two messages make two rows. Sign-in token events keep today's collapsing. People's events keep today's behaviour.
- One action makes one row: where a module already records it, no second generic row is added.
- A write route with no specific wording still records a row (module, route action, resource id), so a new endpoint cannot be silent.
- Events recorded before this change that came from an agent account are shown and filtered as Agent.

### Audit log page (Access management → Audit log)
- New **Actor** filter: All, People, Agents, Integrations, System. **Agents** is also a one-click chip above the table.
- The person filter lists agents under an "Agents" group. Choosing one filters to that agent.
- Rows show an "Agent" badge and a Result column. CSV export follows the filters and includes actor kind and result.
- The filter state is in the address (`?actor=agent&who=<id>`), so a view can be linked.

### Agent profile (Access management → Agents → open an agent)
- **Work activity** section (beside the account activity from `agent-identity-provider.md`): newest first, grouped by day, one sentence per event with time and result, "Load more", and "Open in Audit log".
- Empty state: "No activity recorded yet."

### Permissions
The timeline has the same rule as the Audit log: only people who administer roles or the company. The server refuses everyone else. Agents cannot read the log unless their role grants that.

## Journey
1. Admin opens Access management → Agents → New agent, creates `factory-test Scribe` with an `Agent · …` role and a responsible person, and gets its secret.
2. With that client id and secret, the agent gets a token at `/oauth/token`.
3. As the agent: post a message in a CollabIQ channel, create a WorkIQ document, run a query in Explorer on the demo connection.
4. Admin opens Audit log, clicks **Agents**, then picks the agent.
5. Admin opens the agent on Agents and reads its Work activity.

Expected at the end: three rows (message, document, query), each with the agent's name, the Agent badge, resource, result and time; the same three sentences on the agent's Activity.

## Acceptance criteria
See `.factory/acceptance.json` (A1–A14).

## Metric
- Coverage: 100% of write routes reachable by an agent record an event (the coverage test; zero exceptions without a written reason in the test).
- In use: an admin gets from the Audit log to "everything this agent did today" in two clicks.

## Design notes for engineering
- The existing event table can carry this: actor kind in the actor type column (new value `agent`), result from the allowed flag plus `Via` = `denied` or `failed`. No database migration is expected.
- Permission refusals happen before action filters run, so recording them needs to sit around the whole request.
- Existing change recording stores request arguments in the detail. Agent events must not do this for content (message, file, page, query text).
- SignalR hub methods and MCP tools need their own check in the coverage test.
- Logging must never fail or block the agent's action.

## Rulings
- The "on whose behalf" person is not recorded: an agent's own token names no person. · Guessing would be worse than leaving it out. · A later ticket adds delegation.
- This ticket covers agents' actions; people's recording is unchanged. · Keeps the change small. · People's content changes stay partly unrecorded.
- Timeline is admin-only. · Least privilege. · Teammates cannot see what an agent did to their document.
- Plain reads (opening a page or a list) are not added. · The ticket lists create, change, share, query and message. · Today's access checks still record product, connection and board reads.

## Out of scope
Activity view on individual documents, boards or threads; alerts and anomaly detection; streaming to outside systems; recording prompts, responses or content; changing retention; delegation.

## Screens
Critical user journeys: `.factory/cuj/cuj.md`. The app slot did not start while writing this spec, so the Audit log and Activity screens there are mockups; the Integrations screen is a real capture from an earlier slot run.

## Risk
Touches audit recording around authentication and permissions (`backend/.../Services/ResourceGrants`, request pipeline, Audit log API): **owner approval needed**. No migration, settings or CI change expected.
