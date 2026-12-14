# Work in WorkIQ: a board people enjoy using

## User need
The owner, team leads and analysts need to see and move the work of people and AI agents without leaving the place where they read and write (WorkIQ). With 60+ items, today's tall cards, per-card status menus and missing search make the board slow to scan. They also want to ask "what is blocked?" or "what is Relay doing?" and get items they can act on.

Critical user journeys with screen grabs and the flow diagram: `.factory/cuj/cuj.md`. Builds on `docs/features/work-tracker.md`.

## Design

### Place and layout
- Routes: `/workiq/work` (board), `?project=KEY&view=board|list|table|calendar&item=KEY-n`. `/work` (with any query) redirects there, keeping project and item. Work stays out of the top navigation; WorkIQ stays highlighted.
- WorkIQ side menu on the left; Work expands to list the projects the person can see. Header: project name, view tabs **Board / List / Table / Calendar**, search, **Add item**, **Ask PulseIQ**.
- Table: sortable columns (key, title, status, priority, assignee, due, updated). Calendar: month by due date, with a count of items without one.
- Light and dark themes; soft background, rounded column panels, existing ValuePulse tokens and icons.

### Board and cards
- Column header: status icon, name, count, **+**, collapse. Each column scrolls on its own; **+ Add item** at the bottom. Collapsed columns are remembered per person in the browser.
- Card: epic chip (project name when none), type icon and key, title (two lines), priority chip with icon and word (High and Urgent red, Medium amber, Low grey), due-date chip (red when overdue and not Done), label chips, assignee avatar with **AI** badge for agents, comment and link counts only when above zero. No status menu.
- One accountable assignee per item. Stacked avatars (+N) appear on epic swimlane headers and epic cards, showing everyone working under the epic.
- Epics: new item type **Epic**; an item can belong to one epic in the same project. Progress bar and percent appear only on epics with child items (Done children / all children).
- Optional cover image: a link of kind **Cover** pointing to a WorkIQ image file. Shown only to viewers who may open that file; otherwise the card has no cover.

### Move, filter, group, select
- Drag between and within columns; status and order persist for everyone. Keyboard: focus a card, Space to pick up, arrows to move, Space to drop, Esc to cancel; each step is announced to screen readers. A card menu also offers "Move to…" (touch and small screens). A failed or refused move puts the card back and says why.
- Chips (combinable, kept in the URL): **Mine**, **Needs me**, **Agents only**, **Blocked**, **Recently updated** (last 24 hours). Group by **assignee** or **epic** as collapsible swimlanes. In this spec "Agents only" means assigned to an agent; the existing "Agent actions only" history view stays.
- Bulk: select cards or rows, then set status or assignee (up to 100). Each item goes through the same rules and gets its own history and audit entry; refused items are named.

### Panel, blocked, profiles
- The panel holds title, description, status, assignee, priority, type, epic, labels, due date, links and evidence, comments and history, all editable in place where the viewer may. Esc closes (first press leaves a field being edited without losing typed text). Copy link copies the URL with the item key.
- Blocked: a required reason (max 200 characters), optional "who can unblock" (person or agent), time and actor. Shown on card, panel and answers. Unblocking is recorded; moving to Done clears it.
- Work profile: `/workiq/work/people/{id}` shows name, person or AI agent, and their items in progress, in review, blocked and finished this week, limited to what the viewer may see.

### Search and asking
- One server query serves the project search, the chips, global search (Cmd+K, group "Work") and WorkIQ search. Matches key, title, description and comments; results open the panel.
- PulseIQ, Ask PulseIQ in WorkIQ and WorkIQ search gain a **work tracker** source. Items come only from that permission-checked query run as the asker, never from model text.
- Definitions, shared by chips and answers:
  - **Needs me**: not Done, and (assigned to me, or I am named to unblock it, or it is In review and I created it).
  - **Working on X**: In progress or In review items matching X; if none, say so and show other matches.
  - **What is <name> doing**: that assignee's In progress, In review and blocked items.
  - **Finished this week**: moved to Done since Monday 00:00 in the asker's time zone, taken from history.
- Answer: a one-line summary, then PulseIQ answer cards (key, title, status, priority, assignee avatar and AI badge, last update, progress when known) grouped by person (or status when one person is asked about). Card opens the panel; name opens the profile; **Show on board** opens the matching filtered view. Long lists show 20 with "n more on the board".
- Unknown name: say no person or agent by that name was found. Ambiguous name: ask which. Nothing matching: say "Nothing is blocked" (or equivalent). No work access: say you have no access to work items, with no titles or counts.

### Rules for data and agents
- No new permissions: `work:read` to see and ask, `work:write` to change, `work:admin` as today. Agents follow the same rules through REST and MCP, including block/unblock and epic, with history and audit.
- Database changes are **new tables only** (blocked state, epic membership). No change to existing tables.

## How this beats the market
1. **Blocked explains itself:** reason, who can unblock and how long it has waited, on the card, panel and answers.
2. **One meaning of "Needs me":** the chip, PulseIQ and search use the same query, so they never disagree.
3. **People and agents on one footing:** same card, same assignee field, same rules, with a clear AI badge and history naming who did what.
4. **Answers are a work list:** permission-checked cards you can open, with a link to the person or agent and to the matching board view.
5. **The whole board works from the keyboard,** with spoken announcements, and every open item has a shareable address.

## Journey
1. Sign in as the owner. Choose **WorkIQ**, then **Work** in the side menu, then **Agent factory**.
2. Scan compact cards; collapse Done.
3. Search "org chart"; clear. Turn on **Agents only**, then group by assignee.
4. Drag a card to In progress; move another with the keyboard.
5. Open a card; mark it blocked with a reason; comment; press Esc.
6. Select two cards and change their assignee.
7. Press Cmd+K and type an item key; open it.
8. Choose **Ask PulseIQ** and ask "what is blocked?"; open an item and a profile from the answer.
Expected at the end: every change is visible after reload, in history and in the answers.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1–A30). "Agent factory" is the project on the local slot (62+ items). QA creates anything extra with a `factory-test` prefix and deletes it afterwards; launch material uses clean demo data.

## Metric
- Median time from opening Work to opening the wanted item (target: under 10 seconds).
- Share of blocked items with a reason (100% by design) and median time blocked (trend down).
- Share of work questions whose answer leads to opening an item or profile (target: 40%).

## Out of scope
Custom statuses or fields; column limits; saved views; multiple assignees per item; dependencies between items; sprints and roadmaps; sub-tasks below epic children; file uploads on items; notifications; creating or changing work by asking PulseIQ (answers are read-only); live multi-user updates without reload; approvals inside "Needs me".

## Risk
- **Database migration**: new tables only, so eligible for Atlas approval under the additive rule. Any change to an existing table needs the owner.
- **Access**: no new permissions or role changes intended; search, answers and profiles read work data and must enforce `work:read` and company scope. Changes to access policy, auth or settings files need owner approval.
- No secrets, CI or deployment changes; no new data deletion.

## Rulings
- One assignee stays; stacked avatars are for epics. Why: clear accountability and the request names "assignee". Cost if wrong: a later additive change.
- Progress only for epics; covers come from WorkIQ files; no attachments. Why: no invented numbers, no new storage, no external image loading. Cost if wrong: fewer visual cues than the inspiration.
- Ticket stays one spec although large. Suggested build order: move and cards (A1–A8), board tools and panel (A9–A19), search and asking (A20–A30). Cost if wrong: a large PR; the manager may split along these lines.
