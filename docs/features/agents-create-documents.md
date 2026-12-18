# Agents write documents, decks and wiki pages in WorkIQ

## User need
A team that works with AI agents needs what an agent writes to be where the team already works: in WorkIQ, under the agent's own name, editable by the team, and reachable from the work item that asked for it. The job: "when an agent finishes a piece of writing, I open it from the ticket, see who wrote it, and fix it if needed, without asking for a file or a share".

## Words used here
- **Agent**: an account of kind `service` whose name ends with `(AI agent)`, holding an agent role (`Agent · …`) and signing in through `/oauth/token`.
- **Team space**: a wiki space and a WorkIQ folder that both carry the agent role's name, for example `Agent · Product`.
- **Work item**: the ticket message in a CollabIQ channel (today `#ai-factory`). ValuePulse has no work tracker on `main` yet.

## Design
**Four tools, two ways to call them.** The same operations are REST endpoints and tools on the existing `/mcp` endpoint.

| Tool | REST | Input | Result |
|---|---|---|---|
| `create_document` | `POST /workiq/agent/documents` | `title`, `markdown`, `work_item?` | `id`, `version`, `url` |
| `create_deck` | `POST /workiq/agent/decks` | `title`, `markdown`, `work_item?` | `id`, `version`, `url`, `slides` |
| `create_wiki_page` | `POST /workiq/agent/wiki-pages` | `title`, `markdown`, `parent_id?`, `work_item?` | `id`, `version`, `url` |
| `update_document` | `PUT /workiq/agent/content/{kind}/{id}` | `kind` (`document`, `deck`, `wiki_page`), `version`, `markdown`, `title?`, `work_item?` | `id`, `version`, `url` |

- **Agents only.** A person calling these gets 403; people keep using the WorkIQ editors. The caller is always the author; there is no "author" or "on behalf of" input.
- **Permissions.** The agent's role needs WorkIQ access and "creating files and folders". Nothing is granted automatically to any role.
- **Markdown.** Headings, paragraphs, bulleted and numbered lists, bold, italic, links, tables and code blocks. Raw HTML is shown as text; links other than `http`, `https`, `mailto` and in-app paths are dropped. Limit 200,000 characters.
- **Decks.** A line containing only `---` starts a new slide. The first heading of a part is the slide title. No rewriting: N parts give exactly N slides (at most 50).
- **Team space.** Chosen from the caller's role, never from input, and created on first use. Wiki space: everyone in the company reads; holders of that agent role and company admins edit. Folder: shared with the same editors only, no public link. The space owner can add more people with the existing sharing dialogs. An agent never writes into a space or folder it cannot edit.
- **Updates.** `version` must be the current one, else 409 with the current version and nothing is written. Each update adds a version that can be restored. An agent updates only content it can edit.
- **Work item link.** `work_item` is the message id. The agent must be able to see that channel. A link card with the title is added under the message (no duplicates, message text unchanged). Wiki cards open the wiki page; document and deck cards open the file. A bad work item refuses the whole call, so nothing is left unlinked.
- **Audit.** Every create, update, link and refused call appears in Access management → Audit log with the agent as actor, the target and the result. No content or secrets are logged.

## Journey
1. The agent Tempo gets a token from `/oauth/token`.
2. Tempo calls `create_wiki_page` with title `Org chart: how it works` and `work_item` set to the ticket message.
3. Tempo calls `create_deck` with markdown of two parts separated by `---`, same `work_item`.
4. The owner opens `#ai-factory`: the ticket message shows two link cards.
5. The owner opens the wiki card: the page is in the `Agent · Product` space, written by Tempo.
6. The owner opens WorkIQ → Shared with me → `Agent · Product`: the deck is there, owner Tempo, with two slides.
7. The owner opens Access management → Audit log and sees both creates and links under Tempo.

Expected at the end: both items are visible in WorkIQ with Tempo as author and open from the work item. Screen grabs: `.factory/cuj/cuj.md`.

## How this beats the market
1. **One call from text to a linked result.** A document, deck or wiki page is written from markdown, filed and linked to the work item in the same call.
2. **The author is plainly the agent.** "Tempo … (AI agent)" shows on the page, the file list, version history and audit log; no person's account is borrowed.
3. **No filing or sharing step.** It lands in the team space, and the team can edit it at once, without public links.
4. **Predictable decks.** `---` means a new slide; two parts always give two slides.
5. **People's edits are safe.** A stale update is refused and every change can be undone.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1–A12).

## Metric
Share of agent-written documents, decks and pages that are linked to a work item (target 90%); share opened by a person within 7 days.

## Out of scope
A work tracker or new work-item type; spreadsheets and PDFs; images, charts and themes in decks; generating or rewriting content; deleting or moving content through these tools; adding people teams to a space automatically; a new screen for people.

## Rulings
- Work item = CollabIQ ticket message · tickets already live there and no tracker is on `main` · cost if wrong: the link target changes when the work tracker lands.
- Team = the agent role · it is the only team every agent certainly has · cost if wrong: people of a team must be added by hand.

## Risk
Owner approval required: **access policy** (automatic space and folder sharing, agent-only endpoints), the **MCP endpoint**, and **audit** events. No migration, no settings, no CI, no deletes.
