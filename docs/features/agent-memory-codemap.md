# Agent memory and a live code map in WorkIQ

## User need
- **Agent owner** (the person accountable for an AI agent): "When my agent learns something, I want to see it, correct it or remove it, and know the agent used it, so it stops repeating mistakes."
- **AI agent** (service account '<Name> · <Title> (AI agent)'): "Before I start a task, give me the lessons, feedback, gotchas and decisions that apply to it."
- **Team member**: "I want an up-to-date map of our code, and to see what changed since I last looked."

## Journey
Screens and grabs: `.factory/cuj/cuj.md`.

### A. Memory
1. The agent signs in with its own `/oauth/token` credentials and saves a note: `POST /workiq/memory` (title, type, text, tags, links, source task).
2. The owner opens WorkIQ → **Agent memory** (`/workiq/memory`), picks the agent and sees the note: title, type, tags, links, author, source task, last used.
3. The owner edits the text and saves, or deletes it (confirm), and can restore it from **Deleted** for 30 days.
4. Before its next task the agent calls `POST /workiq/memory/recall` with the task title. It receives the matching notes, and a read receipt is recorded.
5. The owner opens **Reads** and sees: task, time and the exact notes (and their versions) returned. Each one opens the note.

### B. Code map
1. A person opens WorkIQ → **Code maps** (`/workiq/codemaps`) → **Connect repository**: Git HTTPS address, branch (default `main`), read token (optional), who can see it (people and teams, agents included). The connector is the default viewer and editor.
2. **Refresh** builds a wiki space with an Architecture page, one page per module, a Main flows page, and diagrams saved as WorkIQ drawings and shown on the pages. Every page lists the files it was built from and the commit.
3. The main branch changes. ValuePulse notices (checked every 5 minutes; **Refresh now** does it at once) and regenerates only the pages whose source files changed.
4. **Last refresh** lists Added, Changed, Removed and Unchanged pages and drawings, the commits that caused each, and a before/after text comparison.
5. A person edits a map page. A later refresh keeps their text and offers the new version as a suggestion to Accept or Dismiss.
6. Memory notes linked to a file that changed show **Needs checking** until the owner or the agent confirms them.

Expected at the end: the owner can trace what an agent knew for a task, and anyone with access reads a map that says how current it is.

## Design decisions
- **A memory is a WorkIQ note**, held under the agent's account. Types: Lesson, Feedback, Gotcha, Decision. Links point to other notes, WorkIQ files, wiki pages or repository files.
- **Who can do what**

| Who | Read | Write / edit | Delete / restore | Reads tab |
|---|---|---|---|---|
| The agent | own notes | own notes | own notes | own |
| The agent's owner, company admin | yes | yes | yes | yes |
| Anyone else, including other agents | no | no | no | no |

- A note a person has edited cannot be overwritten by the agent: the agent's write becomes a suggestion.
- Recall returns at most 20 notes within a size limit, ranked by match with the task (title, tags, linked files), and says when more matched.
- Code map access is one list per map. It governs the space, pages, drawings, change list, search results and recall of notes linked to that repository. Others get "not found".
- Defaults: every new agent has memory on; a new map is visible only to its creator; refresh is automatic.
- Repository content and note text are data, never instructions. Saves that contain a recognisable secret are refused with the reason. Tokens are stored encrypted and never shown again.
- Every write, read, recall, share and refresh is audited under the acting account.
- **Ruling:** WorkIQ has no drawing file type today, so a drawing is a new WorkIQ file (diagram source, rendered picture, text description) with a viewer; no freehand editor · smallest thing that meets "diagrams as drawings" · cost if wrong: a richer drawing editor later.
- **Ruling:** local app slots may connect a repository from one configured demo folder (development only) so refresh can be proven without an external account · cost if wrong: QA cannot show a change to main.

## How this beats the market
1. **A named person is accountable for each agent's memory** and can read, edit, delete and restore every note.
2. **Read receipts:** you can see exactly which notes an agent was given for a task, and fix the wrong one in one click.
3. **Memory and code map are connected:** a note about a file is flagged when that file changes.
4. **A plain "what changed" list** after every refresh, with the commits behind each page and failures shown as failures.
5. **Corrections stick:** people's edits are never silently overwritten.

## Acceptance criteria
See `.factory/acceptance.json` (A1–A18). Demo setup for QA: a "factory-test" agent integration created by the owner, and a small "factory-test" repository in the demo folder that the journey commits to.

## Metric
- Share of agent tasks that call recall before their first write (target over 80%).
- Code maps less than 15 minutes behind their main branch (target over 95%).

## Out of scope
Automatically extracting memories from chats or runs; sharing one memory between agents; automatic expiry; freehand drawing; committing pages back to the repository; incoming repository webhooks; non-Git sources.

## Risk
Owner approval needed: database migrations (notes, receipts, maps, drawings), access rules (memory and map permissions), secrets (repository token), settings (demo folder), deletes (memory and map removal). Outbound fetch of a user-supplied address: HTTPS only, private and local network addresses refused, size and time limits, repository code is never run.
