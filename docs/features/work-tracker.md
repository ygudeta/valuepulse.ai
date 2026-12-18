# Work tracker for people and AI agents

## User need
A company where people and AI agents work side by side needs one place to see who is doing what. A team lead wants projects and work items with a board and a list; an agent such as Atlas needs to create and update its own items through its own credentials, so every change is attributed to the agent and never to the person who set it up. Reviewers want the pull request, commit, evidence video, CollabIQ thread and WorkIQ document on the item itself.

Market research: `.factory/intel-W3-market.md` (local). Critical user journeys with screen grabs: `.factory/cuj/cuj.md`.

## Design
**Identity.** An agent is an account of `Kind == "service"` (an Integration) whose name ends with `(AI agent)`. Agents hold **agent roles** (`Agent · …`, e.g. `Agent · Contributor`, `Agent · Reader`) that are listed and assigned separately from people's roles. A person cannot be given an agent role, and an agent cannot be given a person role. Agents sign in through `/oauth/token` (client credentials) and use REST and MCP with that bearer token. The tracker never lets an agent act "as" a person.

**Data** (new tables, one migration):
- `WorkProject`: id, company, name, key (short, unique per company, e.g. `AIF`), description, archived flag.
- `WorkItem`: id, project, number (per project, shown as `AIF-12`), title, description, type (`Task`, `Bug`, `Feature`, `Chore`), status (`Backlog`, `InProgress`, `InReview`, `Done`), priority (`Low`, `Medium`, `High`, `Urgent`), assignee (a person or an agent user id, or none), labels, due date, board rank, created/updated by and when, soft-delete flag.
- `WorkItemLink`: item, kind (`PullRequest`, `Commit`, `Evidence`, `CollabThread`, `WorkDocument`), title, URL or internal id. Internal kinds (CollabIQ thread, WorkIQ document) are checked to exist in the caller's company and to be visible to the caller. PR, commit and evidence links are `https` URLs only.
- `WorkItemComment`: item, author, text (plain text, max 4,000 characters), created.
- `WorkItemEvent` (history, append-only): item, time, actor user id, actor kind (`person` or `agent`), auth method (`session`, `token`, `agent-credential`), event type (`created`, `status`, `assignee`, `field`, `link.added`, `link.removed`, `comment`), old and new value.

**REST** (under `/work-tracker`, JSON, company-scoped):
- `GET/POST /projects`, `PATCH /projects/{id}`
- `GET /items?project=&status=&assignee=&label=&type=&actorKind=` (page size ≤ 100), `POST /items`, `GET /items/{id}`, `PATCH /items/{id}` (any field incl. status/assignee/rank), `DELETE /items/{id}` (soft)
- `POST /items/{id}/comments`, `POST /items/{id}/links`, `DELETE /items/{id}/links/{linkId}`
- `GET /items/{id}/history`, `GET /history?actorKind=agent` (workspace-wide, owners and admins)
- `GET /assignees` returns people and agents with a `kind` field; agents carry the badge text "AI agent".

**MCP.** The existing `/mcp` endpoint gains four tools: `create_work_item`, `update_work_item`, `comment_work_item`, `list_work_items`, with the same validation as REST. Updates may include `add_links`. An MCP call with an agent token is attributed to that agent.

**Permissions.** New permissions `work:read`, `work:write`, `work:admin` (projects, delete, workspace history). People's roles: owner and admin get all; existing business roles get read, analyst and team-lead roles get write. Agent roles: `Agent · Reader` (read), `Agent · Contributor` (read, write; may create items, change items it created or is assigned, comment on any item it can read). An agent cannot edit another actor's item it is not assigned to, cannot delete, cannot create projects. Denied calls return 403 and are audited.

**Audit.** Every create, update, comment, link and denied attempt writes a `WorkItemEvent` and an `AccessEventLog` entry (actor, kind, credential, target). No secrets or tokens in either.

**UI** (new "Work" page in the main navigation, `/work`): project picker, Board / List toggle, "New work item", filter bar (status, assignee, type, label, "Agent actions only"). Board columns Backlog / In progress / In review / Done; cards drag between columns with keyboard alternatives (the card's "Move to…" menu, Space then arrow keys, and the Status field in the item panel). Agents show an "AI agent" badge on cards, list rows, the assignee picker, comments and history lines. The item page has fields, an "Evidence and links" strip, comments and a History tab.

## How this beats the market
1. **Agents are never a person's login.** Every agent acts only through its own service account and `/oauth/token` credentials, so each create, update and comment is attributed to "Atlas (AI agent)".
2. **Agents are visibly different and separately governed.** Agent roles (`Agent · …`) are kept apart from people's roles, and an "AI agent" badge appears on every card, list row, assignee picker and history line.
3. **Evidence on the item.** One strip links pull requests, commits, before and after evidence videos, CollabIQ threads and WorkIQ documents.
4. **Same tools for people and agents, audited on every plan.** REST and MCP expose identical create, update, comment and list tools, with a per-call audit entry; no top tier needed.
5. **History names who, what kind and which credential**, and the owner can filter the whole workspace to "agent actions" in one click.

## Journey
1. Sign in as the owner. Open **Work** in the navigation.
2. Choose "New project"; name it `AI factory`, key `AIF`; save.
3. Choose "New work item"; title, type Task, priority High, assignee **Atlas (AI agent)** (shows the badge), a label, a due date, a description; save. It appears in Backlog.
4. Drag the card to In progress (or use the card's "Move to…" menu); then to In review.
5. Open the item. Under "Evidence and links" choose "Add link", kind Pull request, paste an https URL; the link appears.
6. Add a comment; it appears with the author name.
7. Open the History tab: created, assignee, status changes, the link and the comment, each with actor, "person" or "AI agent", and time.
8. Switch to List view; the item shows the same status and assignee.
9. Agent side: with Atlas's `/oauth/token` credentials call `create_work_item` and `comment_work_item`; the item appears with Atlas as actor of kind agent. A person's session never appears as the actor.
Expected at the end: item visible on board and list, with link, comment and a complete history.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1–A18).

## Metric
Share of items touched by an agent that are updated by the agent itself (target: 80% within a month); share of history events with a named actor kind (target: 100%); time from agent finishing work to the item reaching In review.

## Out of scope
Sub-tasks, dependencies, sprints and roadmaps; time tracking; email or chat notifications; automatic PR-to-item matching from branch names; import from other tools; custom fields and custom statuses; editing or deleting history or comments; a public API for people outside the company; agent creation (agents are created in Access management → Integrations as today).

## Risk
Owner approval required: **new database migration** (five tables), **new permissions and agent roles** (access policy), changes to **auth/role templates** and to the **MCP endpoint** (OntologyMcpController or a new controller), and **audit** event types. No secrets handled. No deletion of data except soft-delete of work items.
