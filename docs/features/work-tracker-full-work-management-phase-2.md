# Work phase 2: subtasks, dependencies, dates, kinds, recurrence, attachments, multi-home

Phase 2 of the approved spec `work-tracker-full-work-management.md` (acceptance A12-A20). Critical user journeys, screens and flow diagram: `.factory/cuj/cuj.md`.

**Precondition for Build:** phase 1 (inbox, following, undo, approval decisions; A1-A11) must be in `main`, and this branch updated from it. When this spec was written it was not: it exists only on `feat/eng-docs-editor-work-tracker-full-work-management`. Do not rebuild any of phase 1 here.

## User need
A team lead or owner, working beside analysts and AI agents, needs to break work into parts, say what waits on what, put dates and effort on it, ask a person to sign off, and repeat routine work, without copying items or chasing people to say "you can start now".

## How this beats the market
1. **See the ripple before it happens:** moving a blocker's date lists every affected item, with owner and old and new dates. Nothing moves until Confirm, and one Undo reverses it all.
2. **Only a person signs off:** agents are refused on every route, and a rejected approval never releases the work waiting on it.
3. **Unblocking is a handoff:** when the last blocker is done, the owner, a person or an AI agent, is told what cleared and what is due.
4. **Repeats never double:** one completion makes one next item, subtasks included; reopening and finishing again makes nothing.
5. **Files never leak:** a file the viewer may not open shows only "Restricted file", on screen, to screen readers and in every API answer.

## Design
Everything is added to the existing item panel, inbox, Board, List, Table and Calendar. Permissions are unchanged: `work:read` to see, `work:write` to change, AI agents change only their own items (REST and MCP alike). Every rule below is enforced on the server. Every change is in history.

- **Subtasks:** "Add subtask" in the panel creates a real item in the same project (title, assignee, due date). The top item is level 1; a child of a level-5 item is refused. "Parent" can be changed; choosing the item itself or a descendant is refused. The parent shows "done/total" over its direct subtasks in the panel and on its card. Finishing all subtasks does not close it. Deleting a parent leaves its subtasks as top-level items.
- **Dependencies:** "Blocked by" and "Blocking" in the panel, also across projects. A cycle of any length is refused. While any blocker is open the dependent shows **Waiting** (icon and word) in the panel and on its card. When the last one is Done, the dependent's assignee gets one inbox entry naming it. This is separate from the manual Blocked with reason.
- **Date warning and shift:** if a blocker's due date is after a dependent's start, both panels warn and the dependent's owner is notified. **Shift them too** lists every item that would move, down the whole chain: each new start equals the new blocker due date and the duration is kept. Done items do not move. Cancel changes nothing. Confirm applies all or none; one Undo restores all. If the caller may not change one of them, or dates changed since the preview, it is refused and says which.
- **Start, due, effort:** calendar days; effort is hours from 0 to 1000. A start after the due date is refused: "Start date must be on or before the due date."
- **Kinds:** Milestone (diamond, due date only, no start or effort) and Approval. The assigned person chooses Approve, Request changes or Reject, in the panel or the inbox row; the decision, who and when show on the panel; the requester is notified. Agents may request, never decide.
- **Repeat:** none, daily, weekly, monthly; needs a due date. The first move to Done creates one next item with start and due moved by the interval (monthly: same day, or the last day of a shorter month), and the same assignee, title, description, priority, labels, effort, projects and attachments. Subtasks are copied as not started, with dates moved the same way. Comments, links to evidence and dependencies are not copied. Both histories link to each other. It never creates a second copy.
- **Attachments:** "Attach file" picks an existing WorkIQ file and opens it with the viewer's own file permission. No new upload store. A viewer without access sees "Restricted file": no name, type, size or link.
- **Multi-home:** "Add to project" shows the item in a second project's Board, List and Table with the same key and the same fields, comments and history. Removing it there keeps it in the home project; the home project cannot be removed.

## Journey
1. WorkIQ, Work, open a project item. Set start, due and effort. Try a start after the due date.
2. Add a subtask with an assignee and due date, open it and add a subtask to it.
3. Add "Blocked by" another item. Open that blocker and move its due date past the start; choose Shift them too, check the list, Confirm, then Undo.
4. Finish the blocker; as the dependent's assignee, read the inbox entry.
5. Create a milestone and an approval; as the approver, Approve from the inbox row.
6. Set Repeat weekly and move the item to Done.
7. Attach a WorkIQ file and open it; view the item as a user without access to the file.
8. Add the item to a second project, edit its title there, remove it again.

Expected at the end: every change survives reload, shows in history and reads the same in both projects.

## Acceptance criteria
`.factory/acceptance.json` (A12-A20, copied unchanged from the approved list). Reading notes for QA:
- A20 is checked on each project's existing **List** tab; in-row editing and sections come in phase 3.
- A14 is checked on the item panel; the timeline arrives in phase 3.
- A16 and A19 refusals are shown from both sides (owner allowed; agent or `--as 13` refused). `--as 13` needs `work:read` and no access to the attached file.
- The approved list's A52 still applies to the screens added here: axe AA in light and dark, usable at 390 px, all actions by keyboard.

## Metric
Share of open items with a due date (trend up); share of dependent items started within one day of being unblocked; date shifts undone (should stay low).

## Out of scope
List in-row editing and saved views, Timeline, sections, bulk edit (phase 3); custom fields, rules, forms (phase 4); workload (phase 5); search, PulseIQ and new MCP tools (phase 6); dependency types other than finish-to-start, lag; automatic shifting without confirmation; custom repeat patterns; new file uploads; per-project permissions.

## Risk
- **Database migration:** new tables only (item schedule with start, effort, parent and repeat; dependencies; extra project membership). No existing table changes. Eligible for Atlas approval.
- Access policy, settings, startup, CI: no change intended.

## Rulings
- A rejected approval keeps its dependents Waiting ("<key> was rejected") until the link is removed. Why: finished is not the same as agreed. Cost if wrong: one extra click to release.
- A repeat copies subtasks but not dependencies or comments. Why: the routine's steps repeat, last week's discussion does not. Cost if wrong: users delete copied subtasks or re-add a blocker.
- The spec builds on unmerged phase 1. Why: A13, A14 and A17 need its inbox and undo. Cost if wrong: Build waits, or integration points are reworked.
