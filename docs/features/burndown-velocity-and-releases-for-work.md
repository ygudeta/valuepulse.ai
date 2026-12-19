# Burndown, velocity and releases for Work

Critical user journeys, screens and flow diagram: `.factory/cuj/cuj.md`. Market notes (local only): `.factory/intel-A31-market.md`. Coverage of the market notes is partial (releases in particular), so the claims below are about ValuePulse only.

**Precondition for Build:** sprints and backlog with story points (A22) must be in `main` and this branch updated from it: sprints, sprint membership, story points, Start and Complete, and Work's history. Do not rebuild any of them. If they are missing when Build starts, stop and write a Ruling.

## User need
A team lead wants to know, during and after a sprint, whether the team is on track (burndown), how much it really delivers sprint after sprint (velocity), and what is going into the next release and whether it is ready (releases, with notes drafted from finished items). People and AI agents work in the same sprints, so the reports must count both, with the same rules.

## How this beats the market
1. **Charts you can audit.** Every chart has a data table beside it by default, and every point (a day, a sprint, a release segment) opens exactly the items behind it.
2. **Past days never change.** Burndown is rebuilt from item history, so a day that has ended keeps its figure. Points added to or removed from the sprint are marked on the day it happened.
3. **Honest about thin data.** Velocity shows committed and completed points for the last 6 sprints and says "Not enough history yet" for a first sprint. It never guesses a trend.
4. **Release readiness in one view.** A release shows progress and its blocked items together, with the reason each is blocked.
5. **Release notes you can trust.** Draft release notes writes an editable wiki page from Done items, listing only items the author may see, labelled with who or what drafted it and which items it used. Nothing is published until a person asks.
6. **People and agents side by side.** Agent-assigned items are counted like any others and can be told apart in the data table and drill-downs (agent icon and the word "Agent", not colour alone).

## Design
Everything is added to the existing Work screens (`/workiq/work`). Opt-in follows sprints: a project without sprints shows no Report, Velocity or Releases entries and reads exactly as today.

Permissions: `work:read` to see every chart, table, release and its progress; `work:write` to create or edit releases, add or remove items, mark Released and Draft release notes. No new permission names. Every rule is enforced on the server (REST and MCP alike). AI agents may read reports; they may not create, edit or mark Released a release (a lead's decision, refused on REST and MCP).

### Reports (inside a project that has sprints)
A **Report** area in the project, with two tabs, **Burndown** and **Velocity**, and a **Releases** view next to Backlog.

#### Burndown (per sprint)
- **Where:** the Report tab of the active sprint (preselected); a sprint picker switches to any planned, active or completed sprint of the project.
- **Chart:** a line of remaining points at the end of each day from sprint start to sprint end, against an ideal line, a straight line from the sprint's starting scope on day 1 to 0 on the end date. Today is marked; days after today (active sprint) show no line, not a projection.
- **Scope changes:** a marker on the day an item was added to or removed from the sprint after it started, with a tooltip and a legend entry ("+5 points added: KEY-12"). The ideal line is computed from the scope at start, so a scope change moves "remaining" and never rewrites the ideal. The data table has columns Added and Removed for each day.
- **Source of truth:** the figures come from Work's item history (sprint membership changes, status changes into and out of a Done status, points changes), replayed for each day as of the end of that day (in the project's time zone, the same as the board). Nothing is read from "today's" state for a past day. A change made later (for example an item reopened on day 6) shows on day 6 and after, never on day 3. For the active sprint the current day is shown as of now and is finalised at the end of the day.
- **Arithmetic (testable):** for day D, remaining(D) = sum of points of items that are in the sprint at the end of D and not in a Done status at the end of D. Items with no points count 0 and are listed as "N items not estimated". An item that moves in the sprint's start day before Start counts in the starting scope. An item whose points change during the sprint counts with the points it had at the end of each day.
- **Data table:** under the chart, always shown (it can be collapsed to a link, but is present for screen readers): Day, Remaining, Ideal, Added, Removed, Completed. Each row's Remaining, Added, Removed and Completed value is a link.
- **Drill-down:** clicking a point (or its table cell, or pressing Enter on a focused point) opens a side list of exactly the items behind that figure on that day (for Remaining: the items counted; for Added: the items added that day), each with its key, title, points, assignee (agents marked "Agent") and status, and each opening the item panel. The list's points total equals the figure clicked.
- **States:** a sprint that is planned (not started): "This sprint has not started. The burndown begins on <date>." with the planned scope shown as numbers only. An active sprint on its first day: one point plus "Day 1 of N. The line fills in as days pass." A sprint whose items have no points: "No story points on this sprint's items, so there is nothing to burn down. Add points in the Backlog." with the item count. A completed sprint is final and labelled "Final".

#### Velocity (per project)
- **Chart:** grouped bars, one pair per sprint for the last 6 completed sprints, oldest to newest: **Committed** (points of items in the sprint at the moment it started) and **Completed** (points of items in a Done status at the moment the sprint was completed, including items added after start, as the burndown shows). Both come from history and are frozen once the sprint is completed.
- **Average:** a line for the average of completed points across the sprints shown, labelled with how many sprints it uses.
- **Data table:** Sprint, Dates, Committed, Completed, Added after start, Removed after start, Agent share (points completed on agent-assigned items).
- **Drill-down:** clicking a bar opens the items behind it (committed items with their final status, or completed items).
- **States:** no completed sprint: "Velocity needs at least one completed sprint. Complete the active sprint to see it here." With one completed sprint: the single pair is shown, labelled "First sprint. A trend needs at least 2 sprints." and no average line. Fewer than 6: shows what exists, no padding. A completed sprint with no points shows 0 with "N items not estimated".

#### Respecting work:read
Charts, tables and drill-down lists include only items the viewer may see (same rule as the board). If the viewer cannot see some items of the sprint, the figures count only the visible items and the report says "Figures count the N items you can see; N items are hidden from you." A viewer without `work:read` gets the usual 403 message and no data.

### Releases
- **Opt-in with sprints.** A **Releases** view next to Backlog lists releases with name, target date, state (Unreleased, Released), progress bar and counts.
- **Create:** a person with `work:write` chooses **New release**: name (required, 1-80 characters, unique within the project), description (optional, up to 500 characters), target date (optional calendar day; it may be in the past, shown as "Overdue" while Unreleased).
- **Add items:** from the release page "Add items" (search and pick, same filters as the list), from the item panel ("Release" field), or by the row menu "Add to release...". An item is in at most one release. Items may be in any sprint or in none. Removing an item is the same ways. A Released release is read-only for membership except by Reopen (below).
- **Progress and blocked items:** a release page shows: items, points, done (items in a Done status) as count and percent, and by status; a **Blocked** section listing every item in the release that is blocked, with the reason or the blocking item (items marked Blocked with a reason, or with an open "Blocked by" item, in the sense Work already uses for the "Needs me" queue and the board chip), plus a line "N of M items done. K blocked." Each number opens its items. Items not estimated count as items and add 0 to points.
- **Mark Released:** one dialog showing the counts first ("12 items, 9 done, 2 blocked, 1 not done"). If items are not Done, the person chooses for them: **Leave in this release** (the release is marked Released with open items listed in its record) or **Move to another release** (an existing Unreleased one, or a new one). The release gets a Released date (default today, editable, not in the future), is labelled Released, and keeps its record. Marking is a history entry; **Reopen** is available to `work:write` and is also one history entry.
- **Draft release notes:** on a release page, **Draft release notes** (needs `work:write`) creates a new wiki page in WorkIQ, titled "<release name> release notes", from the Done items of the release. It is not saved over an existing page: asking again creates "(2)" or offers to open the existing draft. The page is a normal editable wiki page, owned by the person who asked, not shared with anyone else, and not public.
  - **Content:** grouped by item type (for example Features, Fixes, Other), one line per item "title (KEY)", points not shown. A header line says "Draft written by <name> using the Work release notes writer. Items used: N. Not included: M item(s) you cannot see." (the count only, never titles). Items not Done are not included.
  - **Visibility:** the notes include only items the author may see (the same rule as the board). Items the author cannot see are left out and counted in the header line; no title, key or number from them appears anywhere in the page. The page's own access does not widen anyone's access to an item.
  - **Publish only on request:** the draft is never shared or published automatically, on Released or otherwise. Sharing or publishing is the usual wiki action done by a person. No scheduled or automatic generation.
  - **Agent drafts:** an agent may be asked to improve a draft only by the author through the normal wiki assistant; the header line stays and edits by people and agents remain separate in the page history.
  - **Honest empty:** a release with no Done items: "This release has no Done items yet, so there is nothing to write." and no page is created.
- **History:** create, edit, delete (only a release with no items), add, remove, Released, Reopen and Draft release notes are history entries with who, when, before and after. Undo uses Work's existing control where Work already supports it.
- **Look and accessibility.** Same components as the Work screens. Axe AA in light and dark; usable at 390 px (charts scroll horizontally inside their frame, table below, drill-down opens as a full-width panel); every chart point is reachable by keyboard with a visible focus and a text equivalent; colours never carry meaning alone (line styles, markers, labels); the data table has proper headers. Markers and lines pass contrast in light and dark.

### Storage and history (for Build)
- New tables only: releases, release membership of items, and a daily snapshot-free replay (no stored daily figures: they are computed from history). Sprint start and completion records needed by velocity (committed points at start) are read from A22's sprint record; if A22 does not store committed points at start, Build may add them in a new table, never in an existing one. Item history must record sprint membership changes, status changes and points changes with timestamps; if any is missing in A22's history, the new tables may hold a "work report events" log written from now on. The report then says "History before <date> is not available" for older sprints, never a made-up figure.
- A figure for a past day must be identical on every read until the history itself is edited (history is append-only).

## Journey
1. WorkIQ, Work, open the factory-test project with sprints on and an active sprint "factory-test Sprint" with dated history (seeded through the app for days before today).
2. Open **Report**. The Burndown shows remaining points per day against the ideal line, with a marker on the day a 5-point item was added. Read the data table under it.
3. Click a point on day 4. The side list shows the items behind it. Open one item.
4. Reload and open the same sprint: past days show the same numbers.
5. Open **Velocity**. See committed and completed for the last 6 completed sprints. Click a bar to see the items.
6. Open a project with one completed sprint: the first-sprint message appears. Open a sprint with no points: the empty message appears.
7. Open **Releases**, choose **New release** "factory-test Release 1" with a target date.
8. Add six items. Read progress and the Blocked section (one item blocked with a reason).
9. Mark one blocked item unblocked, move one open item to the next release, and click **Mark Released**. Read the dialog counts first, confirm.
10. Click **Draft release notes**. Open the new wiki page, edit a line, and see that no item the author cannot see appears, and that nothing was shared or published.
11. As `--as 13` (work:read only): reports and the release page are readable, every write control is absent or disabled and every write route answers 403. As a user without access to one item, the figures say they count only visible items.
12. A project that never planned sprints looks the same as before.

Expected at the end: every figure matches its data table and its drill-down list; past days did not move; the draft page exists as the author's only; the release shows Released.

## Acceptance criteria
`.factory/acceptance.json` (R1-R32), all checkable on a local app slot with the test harness (owner token, `--session`, `--as 13`, `--as 15`, `--as 16`). Reading notes for QA:
- Use a project named "factory-test ..." and delete it at the end. Items, sprint and release created by the journey are named "factory-test ...". Dated history is created with the test seeding helper in the app slot (the dev-only route that sets history timestamps), never by changing the clock in production code.
- Burndown arithmetic is proven by unit tests with a table of items and dated events (for example an item completed and reopened, an item added after start, an item removed, points changed, an item with no points).
- Refusals are shown from both sides: owner allowed, `--as 13` (work:read only) refused.
- The existing a11y bar of Work applies to each new screen.

## Metric
Share of active sprints whose Report is opened at least once (trend up); share of releases with notes drafted from Work (and how many of those are edited before sharing); share of completed sprints with a velocity point, and a falling number of release notes edited to remove items the author should not see (should be zero by construction); share of points set on sprint items (target above 80%).

## Out of scope
Cumulative flow; forecasting or completion predictions; version-control integration (no commits, branches or pull requests on a release); time tracking and capacity; custom point scales; reports across projects; scheduled or automatic release notes; publishing outside the workspace; exporting charts as files (the data table can be copied); editing history.

## Risk
- **Database migration (additive):** new tables only (releases, release membership of items, and, only if needed, a work report events log and a sprint start record). No column added to or changed in any existing table. Eligible for Atlas approval via `tools/migration-check.py`.
- Access policy, MFA, secrets, settings, startup, CI: no change. Existing `work:read` and `work:write` only. Release notes creation reuses the existing wiki write path and its access rules; no new sharing path.

## Rulings
- **Figures are replayed from history, not stored per day.** Why: past days cannot drift and no new daily job is needed. Cost if wrong: a slower report on very large sprints (bounded by one sprint's events).
- **Ideal line uses the starting scope only.** Why: scope changes must stay visible as marks, not hidden in a moving ideal. Cost if wrong: a team that wants a re-baselined ideal sees a gap, which the marks explain.
- **No projection on the active sprint and no trend for a first sprint.** Why: honest states over guessing. Cost if wrong: a lead sees less on day 1.
- **Blocked means what Work already means by blocked** (manual Blocked with reason, or an open "Blocked by" item). Why: one meaning across board, inbox and release. Cost if wrong: a release shows an item as blocked that a lead considers waiting.
- **Agents may read reports but not create or change releases.** Why: a release is a commitment a lead makes. Cost if wrong: a lead does it by hand.
- **Draft release notes counts hidden items but never names them.** Why: the author must know the draft is incomplete without learning what exists. Cost if wrong: a count alone might hint at hidden work; an author who objects can ask for it to be dropped.
- **The spec builds on A22 (sprints, points, history).** Cost if wrong: Build waits.
