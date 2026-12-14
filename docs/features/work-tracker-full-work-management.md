# Work: full work management for people and AI agents

## User need
Owners, team leads, analysts, business users and AI agents need to plan, hand over, follow and report work in WorkIQ without keeping a second tool: "what is on my plate", "what changed", "when will it land", "who has too much". Builds on `docs/features/work-tracker.md` and `work-tracker-in-workiq.md`.

Market research was read before writing. Critical user journeys, screen grabs and the flow diagram: `.factory/cuj/cuj.md`.

## How this beats the market
1. **Undo, for people, agents and rules:** reverse your last change, or any single agent or rule change from the item history, with a clear refusal if someone changed the value since.
2. **One "Needs me" queue:** approvals, mentions, blocked items and assignments are decided in the inbox, with the same meaning as the board chip, search and PulseIQ.
3. **One workload for people and agents:** human hours beside each agent's queue, with over-capacity warnings and reassignment in place.
4. **Dependencies that hand off and never surprise:** finishing a blocker tells the next owner; moving a date shows every affected item before anything else moves.
5. **Rules you can rehearse:** "Try on current items" shows what would change before a rule is on, and every run is recorded.
6. **Everything works from the keyboard,** including timeline, calendar and workload moves.

## Design

### Common rules
- Same shell, cards, item panel, chips and answer cards as W22; board style follows the owner's inspiration images (soft columns, compact cards, light and dark). Existing ValuePulse tokens, icons and chart components. Board, Table and `/work` redirect keep working; existing tests are unchanged.
- Permissions: `work:read` to see, `work:write` to change, `work:admin` as today. AI agents change only their own items, through the same rules in REST and MCP. Every change is in history with actor and kind (person, agent, rule).
- Every list, count, chart, notification and answer is filtered by company and permission. An attachment or goal link the viewer may not open shows no title.
- Writes are optimistic; a refused or failed write restores the old value and says why.
- Dates are calendar days in the viewer's time zone.
- Narrow screens: side menu collapses, tables scroll inside their own area, every drag has a menu equivalent.

### Navigation
WorkIQ side menu, under Work: **My work**, **Inbox** (unread count), **Portfolios**, **Goals**, **Workload**, then projects. Routes `/workiq/work/my`, `/inbox`, `/portfolios`, `/goals`, `/workload`, `/forms/{id}`. Project tabs: **Overview, List, Board, Table, Calendar, Timeline, Dashboard, Rules, Forms**.

### My work
Every not-Done item assigned to me, across projects, each in exactly one group, first match wins: **Today** (due today or overdue), **Upcoming** (due in the next 7 days), **Recently assigned** (assigned to me in the last 3 days), **Later** (everything else). Shown in the order Recently assigned, Today, Upcoming, Later. Quick reschedule: Today, Tomorrow, Next week, pick a date, no date.

### Inbox and following
- I follow items I created, am assigned to, commented on or was mentioned in; Follow / Unfollow in the panel.
- Events: assigned to me, @mention, comment, status change, due date moved, due tomorrow, overdue, blocker moved or finished, approval requested or decided. I am never notified of my own action.
- Tabs **Needs me** (the W22 definition), **All**, **Archived**. Mark read/unread, archive, open. In-app only.

### Item detail
- **Subtasks:** real items with own assignee, dates and status; up to 5 levels; cycles refused; parent shows done/total. Finishing all subtasks does not close the parent.
- **Dependencies:** "Blocked by" and "Blocking" between items the person can see; cycles refused. An open blocker shows a Waiting mark. If a blocker's due date moves past a dependent's start, the dependent shows a warning and its owner is notified; **Shift them too** previews each new date and applies only on confirm. This is separate from W22's manual Blocked with reason.
- **Start date, due date, effort hours** (start not after due).
- **Kinds:** milestone (diamond, due date only) and approval (the person assigned chooses Approve, Request changes or Reject; agents can request, never decide).
- **Recurring:** daily, weekly, monthly; moving to Done creates the next one with shifted dates.
- **Comments:** @mention picker, reactions.
- **Attachments:** existing WorkIQ files, opened with the viewer's file permission; no new upload store.
- **Multi-home:** one item in several projects; same fields, comments and history. Its key and home project do not change. Each project has its own section and custom fields for it.

### Project views
- **Sections:** add, rename, reorder, delete (items move to "No section"; items are never deleted). Sections are separate from status.
- **List:** every column editable in place; group by section, status, assignee, priority, due or a single-select field; sort; filter; **saved views** (private or shared with the project).
- **Calendar:** drag an item to another day; keyboard Left/Right/Up/Down after picking up.
- **Timeline:** bars from start to due (one day if only due); drag bar or ends; dependency arrows, red when violated; Week and Month zoom; items without dates listed beside it.
- **Overview:** description, members (informational, grants no access), key dates, status updates **On track / At risk / Off track** with text and history.
- **Speed:** bulk set assignee, due, status, section, priority or delete (delete needs `work:admin` and a confirmation), max 100, refused items named. A 1,000-item list renders only visible rows.

### Custom fields, rules, templates, forms
- Fields per project: single select, number, text, date, person. Editable in panel and List, filterable.
- **Rules:** When (moved to section or status; a field changes; due date passes) then (set field, assign, add comment, move, notify). Created and switched on by people with `work:write`. Actions show as **Rule** in history, or as the agent when an agent's action caused them ("after Relay's change"). A rule's action never triggers another rule. Due-date rules run once per item per due date. Rule history lists ran, skipped and failed with the reason.
- **Templates:** Blank, two built-ins (Product launch, Team requests) and saved ones: sections, fields, rules (switched off until reviewed), sample items with dates relative to a start date. No comments, history, files or members are copied.
- **Forms:** title, intro, questions mapped to title, description, due date, priority or a custom field; target section. Any signed-in person of the company can submit and sees only a confirmation with the item key. No anonymous or public link.

### Portfolios, goals, workload, reporting
- **Progress** of a project = Done items / all items (0 items: "No items"). A **portfolio** lists projects with latest status, progress and owner. A **goal** has an owner, target date and linked projects; its progress is the mean of their progress.
- **Workload:** 6 weeks, rows per person and agent. An item counts in the week of its due date. People: effort hours against 30 h a week; agents: item count against 20 a week; `work:admin` can change a capacity. Items without effort are counted and labelled "no estimate". Drag to another row or Reassign.
- **Dashboard:** open by status, open by assignee, overdue, completed per week (last 8). Each bar opens the matching List.

### Keyboard
Tab+Q (hold Tab, press Q) or Q outside a text field: quick add. `?` shortcut list; J/K move, Enter open, X select, A assign, D due date, G then M my work, G then I inbox, Ctrl/Cmd+Z undo, Esc close. Single-key shortcuts can be turned off in the list. Plain Tab still moves focus.

### Search and PulseIQ
WorkIQ search and global search find items (including custom field text and subtasks), projects, portfolios, goals and forms. PulseIQ answers with cards: my work due today or this week, overdue in a project, what an item is waiting on or blocking, project status and progress, portfolio and goal progress, who is over capacity. Data comes only from the permission-checked query run as the asker.

## Phases
Each phase ships working, tested and recorded, as its own PR.

| Phase | Content | Acceptance |
|---|---|---|
| 1 | My work, inbox, following, mentions, reactions, quick add, shortcuts, undo | A1–A11 |
| 2 | Subtasks, dependencies, dates, kinds, recurrence, attachments, multi-home | A12–A20 |
| 3 | Sections, List, saved views, Calendar, Timeline, Overview, bulk, scale | A21–A30 |
| 4 | Custom fields, rules, templates, forms | A31–A40 |
| 5 | Portfolios, goals, workload, dashboard | A41–A46 |
| 6 | Search and PulseIQ, agent access, themes and accessibility | A47–A52 |

A52 is re-checked in every phase for the screens it adds.

## Journey
1. WorkIQ, Work, **My work**: reschedule an item to Tomorrow.
2. **Inbox**: approve an approval, archive a mention.
3. Project **List**: add a section and a custom field, edit inline, save a view.
4. Open an item: add a subtask and a blocker; attach a WorkIQ file.
5. **Timeline**: move the blocker, preview and shift dependents, undo.
6. **Rules**: try, switch on, move an item, read the rule history.
7. Submit a form; create a project from a template.
8. **Portfolios, Goals, Workload, Dashboard**.
9. Ask PulseIQ "what is overdue?".
Expected at the end: every change persists after reload, shows in history, and matches inbox, charts and answers.

## Acceptance criteria
`.factory/acceptance.json` (A1–A52). QA works in a `factory-test` project and deletes what it creates.

## Metric
- Median time from opening My work to rescheduling an item: under 10 seconds.
- Share of inbox entries acted on or archived within a day: 70%.
- Share of open items with a due date: trend up. Items created by forms or rules per week.

## Out of scope
Email, push or chat notifications; public forms; external sharing or guests; per-project permissions; custom statuses; multiple assignees; formula or multi-select fields; new file uploads on items; lag or other dependency types than finish-to-start; automatic date shifting without confirmation; sprints and time tracking; live multi-user updates without reload; creating or changing work by asking PulseIQ; agent stop controls and spend budgets (follow-up); import from other tools.

## Risk
- **Database migrations:** new tables only (dates and effort, parent, dependencies, sections, project membership, custom fields and values, follows, notifications, reactions, rules and runs, forms, templates, views, updates, dates, members, portfolios, goals, capacity). No column is added to an existing table. Eligible for Atlas approval.
- **Access (owner approval needed):** form submission lets a signed-in person without `work:write` create one item through that form only. Any new permission, role or policy change also needs the owner.
- **Background job:** due notifications and due-date rules run in the existing background worker; settings or startup changes need the owner.
- **Deletes:** bulk delete stays soft delete.

## Rulings
- Sections are separate from status. Why: status drives W22 answers and tests. Cost if wrong: two groupings to explain.
- New data lives in new tables, even where a column would be natural. Why: additive migrations only. Cost if wrong: extra joins.
- Tab+Q is a held chord, with Q as an alternative. Why: Tab must keep moving focus. Cost if wrong: one more shortcut.
- Forms are company-only. Why: the request says "anyone in the company". Cost if wrong: no outside intake.
- Agents never decide approvals. Why: separation of duties. Cost if wrong: a slower agent flow.
