# Sprints and backlog with story points for Work

Critical user journeys, screens and flow diagram: `.factory/cuj/cuj.md`. Market notes (local only): `.factory/intel-A22-market.md`.

**Precondition for Build:** Work phases 1-3 (W23) must be in `main` and this branch updated from it. Do not rebuild any of them. If a phase is missing when Build starts, stop and write a Ruling.

## User need
A team lead plans a project's next stretch of work: ranks the backlog, sizes items in story points, groups them into a sprint with a goal and dates, runs the sprint on the board, and closes it, with people and AI agents planned together under the same rules. Today Work has a board, list, table and calendar but no way to time-box work or size it.

## How this beats the market
1. **People and agents in one sprint table:** totals per sprint and per assignee show AI agents as their own rows beside people, so a team lead sees all the load at once, with the same rules for both.
2. **One points scale everywhere:** 0, 1, 2, 3, 5, 8, 13, 21, shown the same on the card, the panel and the list. Points never mean something different in another view.
3. **Every drag has a keyboard and a menu twin:** moving an item to a sprint or reordering it works by mouse, by keys (with a spoken and visible confirmation) and from a menu; bulk selection uses the same three ways.
4. **Start and Complete are one clear dialog, and one Undo reverses them:** Complete asks where unfinished items go (next sprint or backlog), shows the counts first, and the whole action is one entry in Work's history.
5. **Invisible until wanted:** a project without sprints looks exactly as it does today. Search gains a sprint filter that works the same way as the other filters.

## Design
Everything is added to the existing Work screens (`/workiq/work`): a **Backlog** view tab next to Board, List, Table and Calendar, a points field in the item panel, points on cards and list rows, a sprint filter bar on the Board and in search. Permissions are unchanged: `work:read` to see, `work:write` to change; AI agents change only their own items, as everywhere in Work. Every rule is enforced on the server. Every change is in history and can be undone with Work's existing Undo.

- **Opt-in per project.** A project has no sprint features until a person with `work:write` chooses **Plan sprints** in the project menu (or creates its first sprint). Before that, no Backlog tab, no points on cards that have none, no sprint filter chip: every screen reads as today. Items already in the project are not changed. Turning on is recorded in history.
- **Backlog view.** Lists the project's items that are in no sprint, in a ranked order (the order is stored per project; new items go to the bottom, "Move to top" is available). Above it, one panel per sprint that is planned or active, each with name, goal, dates, item count and points total. The status "Backlog" that items already carry on the board is a status and stays as is; "the backlog" here means items in no sprint.
- **Ranking.** Reorder a backlog item by drag, by Alt+Up/Alt+Down on the focused row, or from the row menu (Move to top, Move up, Move down, Move to bottom). Each way shows and announces "Moved <key> to position N of M". Rank is per project and the same for everyone.
- **Story points.** The allowed values are exactly 0, 1, 2, 3, 5, 8, 13, 21, or empty (not estimated, which is different from 0). Set in the item panel (a choice list) and in the Backlog row; any other value from any route (REST, MCP, agents) is refused with a message naming the allowed values. Shown as a small badge "5" with the label "5 points" for screen readers on the card, the panel and the list row; empty shows nothing on cards and "Not estimated" in the panel. Points are stored in a new table keyed by item; subtasks have their own points and are not rolled up into the parent (the total counts each item once).
- **Sprint.** Name (required, 1-80 characters, unique within the project), goal (optional, up to 255 characters), start and end (calendar days, end on or after start, "End date must be on or after the start date."). States: Planned, Active, Completed. Planned sprints may overlap in dates; only one may be Active.
- **Add items to a sprint.** An item is in at most one sprint. By drag from the backlog or another sprint onto a sprint panel; by keyboard (focus the row, press `M`, choose a sprint from the list, Enter); or by the row menu "Move to sprint...". Moving into a completed sprint is refused. Items move out the same ways ("Move to backlog").
- **Bulk move.** Select rows with checkboxes (Shift+click for a range, Space to toggle by keyboard, Ctrl+A for all), then use the bar's "Move to sprint..." / "Move to backlog". All or none: if any selected item cannot be moved (permission, completed sprint) nothing moves and the message names the first one. One Undo reverses the whole bulk move.
- **Start sprint.** One dialog: name, goal, start, end (prefilled, editable), plus the counts "N items, P points". Refused with a clear message when the project already has an Active sprint ("<name> is already active. Complete it first.") or the sprint has no items. On Start the sprint becomes Active and the board gains a sprint filter.
- **Board filtered to the sprint.** The Board has a "Sprint" filter with: All (default, unchanged), the active sprint (preselected after Start), No sprint, and any other sprint. The filter is in the address so a link keeps it. Columns, cards and moves work as today.
- **Totals.** Each sprint panel and the sprint filter header show: items, points total, points done (items in a Done status), points per assignee. Per-assignee rows list people and AI agents alike, an agent marked with the agent icon and the word "Agent" (not colour alone), plus a row "Unassigned". Items without points count as items but add 0 to points; the panel says "N items not estimated". The same table is shown in the Backlog sprint panel and above the sprint-filtered board.
- **Complete sprint.** One dialog showing done and unfinished counts and points. For unfinished items choose: **Move to next sprint** (pick a Planned sprint, or "Create a new sprint" prefilled with the next name and dates) or **Move to backlog**. Done items stay in the completed sprint, which keeps its record (name, goal, dates, items, points at completion). Refused for a sprint that is not Active. The whole action (state change plus every moved item) is one history entry; Undo restores the sprint to Active and every item to where it was, as long as no one has moved those items since (otherwise Undo names the items it could not restore and restores none: all or none).
- **Search.** Work search and the filter bar gain "Sprint": the filter accepts a sprint name, "active", or "none" (items in no sprint), and combines with the existing filters. Items in the results show their sprint name.
- **Roles.** `work:read` sees sprints, ranks, points and totals. `work:write` is needed to create or edit sprints, rank, set points, move, start and complete. A user with only `work:read` (for example `--as 13`) sees all controls disabled or absent and every write route answers 403 with a plain message. No new permission names.
- **AI agents.** Agents can be assigned to items in a sprint and appear in totals. An agent may set points and move only its own items, the same rule as the rest of Work; it may not create, start or complete a sprint (refused on REST and MCP alike). No new MCP tools are required; existing Work item tools accept a points value and refuse other values.
- **History.** Create, edit, delete (only a Planned sprint with no items, or items are first moved to the backlog) and every start, complete, move and rank change is a history entry with who, when, before and after. Undo uses the same control as other Work changes.
- **Look and accessibility.** Same components as the Work screens. Axe AA in light and dark; usable at 390 px (the sprint panels stack, the row menu replaces drag); every action reachable by keyboard with visible focus; drag is never the only way; moves are announced to screen readers through a polite live region.

## Journey
1. WorkIQ, Work, open the factory-test project. Choose Plan sprints in the project menu; the Backlog tab appears.
2. In Backlog, rank two items: drag one up, move one with Alt+Up, one with the row menu "Move to top".
3. Set points on items: 3, 5, 8 and 13 from the panel and the row; try 4 and see the refusal.
4. Create the sprint "factory-test Sprint 1" with goal, start and end.
5. Drag one item into the sprint, move another with the `M` key, and move three more with the bulk bar.
6. Click Start sprint, check the counts, confirm. Try starting a second sprint and read the refusal.
7. Open the Board; it is filtered to the sprint. Read the totals with an agent row beside the people. Move two cards to Done.
8. Search "sprint:active" and "sprint:none".
9. Click Complete sprint, send the unfinished items to a new sprint; open history, Undo, then complete again and choose backlog.
10. As `--as 13`, try Start and Complete and every other write; all are refused.
11. Open a second project that never planned sprints: it looks the same as before.

Expected at the end: every change survives reload and appears in history; the completed sprint shows its record; the backlog holds the items sent there.

## Acceptance criteria
`.factory/acceptance.json` (S1-S34, all items checkable on a local app slot with the test harness, owner token, `--session` and `--as 13`). Reading notes for QA:
- Use a project named "factory-test ..." and delete it at the end of the journey. An AI agent assignee for the totals check is created in the test tenant with the factory-test prefix.
- Refusals are shown from both sides: owner allowed, `--as 13` (work:read only) refused.
- The existing a11y bar of Work applies to each new screen.

## Metric
Share of active projects with a sprint (trend up); share of sprints completed with all items done or moved on purpose (higher is better); share of points set on sprint items (target above 80%); completed sprints undone (should stay low).

## Out of scope
Burndown, velocity and other charts, and releases (a separate ticket); planning poker or estimation sessions; sprints that span projects; custom point scales; team capacity numbers and over-capacity warnings; recurring or automatic sprint creation; carrying a sprint to another project; per-project permissions; points roll-up from subtasks; changing the existing status names or columns.

## Risk
- **Database migration (additive):** new tables only: sprints, sprint membership of items, backlog rank, story points per item, and the project's "sprints on" flag. No column added to any existing table. Eligible for Atlas approval via `tools/migration-check.py`.
- Access policy, MFA, secrets, settings, startup, CI: no change. Existing `work:read` and `work:write` only.

## Rulings
- **Sprints are opt-in per project, stored in a new table.** Why: "projects without sprints look unchanged" and no columns on existing tables. Cost if wrong: one extra click to turn on.
- **Points are an item-keyed table, not a column, and empty is different from 0.** Why: the migration must be additive, and an unestimated item is not a free one. Cost if wrong: totals say "not estimated" more often than a team expects.
- **Subtask points are not rolled up.** Why: avoids counting work twice. Cost if wrong: a team that sizes only parents sees the parent total as is, which is also correct.
- **Undo of Complete is all or none, and refuses if items moved since.** Why: a partial restore would break the sprint's record. Cost if wrong: the user moves items back by hand.
- **Agents never start or complete a sprint.** Why: this sets who is held to what dates and is a lead's decision. Cost if wrong: a lead does it with two clicks.
- **The spec builds on phases 1-3 of W23 (undo, inbox, subtasks, List editing).** Cost if wrong: Build waits.
