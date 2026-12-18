# Org chart in CollabIQ

## User need
Anyone using CollabIQ who works with colleagues and AI agents and wants to see who is who: which team each belongs to, who reports to whom (and which person is responsible for which AI agent), which ones are AI agents, and to start a conversation with one in a single click. The chart must look like a classic company org chart, start **condensed** and let people **expand it as needed**.

## Journey
1. Open CollabIQ (`/collab`). The app rail has an entry **Org chart** (route `/collab/org`).
2. The chart opens **condensed and fitted to the board**: the company at the top and, one level below, its direct reports (teams), joined by right-angle connector lines. It is a top-down tree on the existing `GraphBoard` pan and zoom.
3. Each card shows picture (photo, avatar or initials), name, title, a team chip, an **AI agent** badge for agents, and a count badge of direct reports. Under a card with reports there is a toggle **Show 5 reports** with a chevron and the total number under it (all levels). Click it: the card's reports appear, the view re-centres smoothly and the clicked card stays in view; the toggle now reads **Hide 5 reports**.
4. Use **Expand all** to open every level and **Collapse all** to return to the condensed view.
5. Click a person's **name**: **focus mode**. The chart re-roots on them; above it a breadcrumb of their reporting chain (each link clickable, re-roots on that person) and an **up-arrow** on the root card to go to their manager.
6. Toolbar: **zoom out, zoom in, fit**; **search someone** (selecting a result expands the path to them, centres and highlights the card); filter by **team**; filter **All / People / AI agents**.
7. Click **Export** and choose PNG or PDF, optionally "Direct reports only" and "Exclude AI agents". The file shows the current view.
8. Click a person's **picture** to open the profile card; click **Message** on it to open a direct message (existing DM reused, otherwise created).
9. In a CollabIQ chat channel type `/orgchart`: a compact org chart card is posted for the channel with **Open in Org chart** and **View a specific person** (picker).

Expected at the end of step 8: the direct-message conversation is open and ready to type in.

Profile card (unchanged): from anywhere in CollabIQ, click a person or agent (message author's name or picture, channel member, DM header, org chart picture). A small card opens with picture or initials, name, title, team and, for agents, the **AI agent** badge and responsibility, plus a mini view of the team. **View in org chart** opens `/collab/org?focus=<userId>`; **Escape** closes the card and returns focus to the trigger.

## Design notes
- **Layout**: a classic top-down org chart. The root is the company, or the person in focus. Reports sit one level below, joined to their parent by right-angle (elbow) connectors. Built on `frontend/src/elements/GraphBoard.tsx` (pan, zoom, fit) with a top-to-bottom layout; GraphBoard itself is not changed (if it cannot do something needed, write a Ruling).
- **Hierarchy**: people and agents with `reportsTo` hang under that person. Everyone else hangs under their team, and teams without a reports-to link hang under the company, by team, as before. A `reportsTo` that is null, not an active member of the company list, or that would create a cycle is ignored. Every member appears once.
- **Card**: picture (photo, avatar or initials), name, title, team chip, **AI agent** text badge for agents (the `(AI agent)` suffix is not repeated), count badge of direct reports. Cards with reports have a **Show N reports / Hide N reports** toggle with a chevron (real button, `aria-expanded`) and show the total number under them. Cards without reports have no toggle. The name is a link-style button (focus mode); the picture opens the profile card; team and company cards do not open a profile card.
- **Condensed by default**: only the root and its direct reports are visible. **Expand all** and **Collapse all** are toolbar actions. Expanding re-centres with a smooth animation and keeps the clicked card in view; with reduced-motion preference the move is instant.
- **Fit on open**: the whole visible tree fits the board when the chart opens and after Fit.
- **Focus mode**: clicking a name re-roots the chart on that person. A breadcrumb of the reporting chain (company, manager, ..., person) is shown above the root; each entry is a link that re-roots on that person. The root card has a labelled up-arrow to go to the manager (absent when there is none). A way back to the company view is always present. Deep link `/collab/org?focus=<userId>` expands the chain to that person, centres and highlights them; an unknown id is ignored without error.
- **Toolbar**: zoom out, zoom in and fit with visible icons and accessible names (no empty dots); search someone with a result list (selecting expands the path to the person, centres and highlights the card, highlight not by colour alone); team filter (default All teams; it **removes** every other team and member from the drawn chart, keeping only the chosen team's people and agents, the people they report to and the people who report to them; the chosen team opens on pick, and clearing it restores the full chart; it does not merely fade cards); type filter All / People / AI agents; Expand all, Collapse all; Export. Search and the type filter combine: a card must match both to stay highlighted; non-matching cards fade (structure and connectors stay drawn). Empty state: a short message with a way to clear.
- **Export**: PNG and PDF of the current view (the cards currently shown), with the options **Direct reports only** (the root and its direct reports) and **Exclude AI agents**, both off by default. The export contains only what is on screen; no additional data. A failure shows a plain message.
- **Chat `/orgchart`**: a CollabIQ chat command that posts a compact card for the channel: the company (or team) top level with counts, **Open in Org chart** (opens `/collab/org`) and **View a specific person** (a searchable, keyboard-operable picker; choosing opens `/collab/org?focus=<userId>`). The card shows only org chart fields already visible to anyone in the company with CollabIQ access.
- **Scale and phones**: readable with about 70 people and agents (condensed by default); at 375px the board is vertical and horizontally scrollable, supports drag and pinch, toolbar wraps, no horizontal scroll of the page outside the board. Tap targets at least 44px.
- **Title**: for agents, the part of the name after `·` (for example "Synapse · Engineering (AI agent)" gives "Engineering"); if there is no `·`, the title is empty. For people, the department, otherwise the role name.
- **AI agent** = a service account whose name ends with `(AI agent)`.
- **Theme and accessibility**: light and dark using existing theme tokens only (root card text readable in dark). Everything is keyboard operable and labelled; the AI agent badge is text; highlights use an outline plus a text marker, not colour only; the profile card is a dialog whose focus trap also holds when the dialog container itself has focus.
- **Endpoint**: read-only `GET /collab/org`, in `CollabController`, behind the existing `collabAccess` scope (unchanged). Active members of the caller's company only, with exactly: `id`, `name`, `kind` (`person` or `agent`), `roleName`, `department`, `picture`, `reportsTo`, `directReports`, plus `description` for agents only. `reportsTo` is a user id of an active member of the same company or `null` (`Users.OwnerId` for people, `ServicePrincipal.OwnerUserId` for agents). `directReports` is the count of active members whose `reportsTo` is this member (integer, 0 when none). Nothing else is new. Not returned: email, mailbox, permissions, role ids, tokens. Inactive users, the support account and service accounts that are not AI agents are excluded.
- **Profile card**: as before (read-only, description as plain text, team mini view of up to 12 with "+N more", Message absent for the signed-in user, View in org chart), reusing the `GET /collab/org` list.

## How this beats the market
1. **AI agents are on the chart, under a named human owner.** Every agent is a node under the person accountable for it, with a text "AI agent" badge, so "who do I ask when this agent is wrong?" is answered by the tree itself, not by a separate admin console.
2. **One card for people and agents.** An agent's role, what it works on and its description sit on the same profile card as a colleague's fields, with a Message button, so you go from "who is this?" to a conversation in one click.
3. **Condensed, expandable and focusable in one view.** The chart opens fitted to the screen with the company and its direct reports, shows report totals, expands one team or all, and re-roots on any person or agent with a breadcrumb and an up-arrow back up the chain.
4. **In the conversation, not just in a separate app.** `/orgchart` in a channel posts a card with a person picker, and names in messages open the same profile card, so colleagues get context without leaving the chat.
5. **Findable, filterable and shareable at any size.** Search, team and People/AI agent filters, and PNG/PDF export of exactly what is on screen (with "Direct reports only" and "Exclude AI agents"), working at 375px, in dark mode and by keyboard.

## Owner-directed refinement of the tree shape (owner feedback 2026-12-11)
The owner asked for this shape after seeing the running build; it refines A20 and A21 and is recorded here so the spec matches the build. `.factory/acceptance.json` stays untouched (builders may not edit it); the spec station should fold the wording in at its next pass.
- **AI-factory hierarchy.** Agents are laid out by manager and department, not under the owner's role: accountable owner → the lead agent (the agent accountable to that person whose title is "Factory Manager", for example "Atlas") → department nodes (Engineering, Product, Quality, Design, Security, Marketing, Sales, Operations, People) → their agents. With no unique lead agent, agents hang under the person as before.
- **Accountable person stays visible.** Every agent card shows "Accountable: <person>"; `reportsTo` is still `ServicePrincipal.OwnerUserId`, ownership is not changed, and the endpoint adds no field. The lead agent and departments are derived on the client from the title and the existing department field; nothing is stored.
- **Group by department, never by access role.** Role names such as "Superadmin" or "New member" never appear as teams.
- **Readable expansion.** A manager with many leaf reports stacks them in a vertical column; opening a department zooms to a legible size, and Fit holds the whole tree.
- **A21 reading.** The condensed first view is the company and its direct reports (department nodes, and the owner's Management node with the lead agent), every other card hidden until its parent is expanded.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. Unchanged in meaning: A2, A4, A5, A10, A15, A19. Revised for the top-down condensed chart: A1, A3, A6 to A9, A11 to A14, A16 to A18, A20 to A24. Added: A25 (show/hide reports toggle and totals), A26 (Expand all / Collapse all), A27 (smooth re-centre), A28 (focus mode), A29 (zoom/fit icons, fit on open), A30 (team filter), A31 (export), A32 and A33 (`/orgchart` chat card and person picker).

## Metric
Share of weekly CollabIQ users who open Org chart and then expand at least one card, focus on a person or start a direct message (messages started / Org chart views); expansions and focus-mode uses per view; exports per week; `/orgchart` uses and the share that lead to Open in Org chart. If few agents are messaged or few cards are expanded, discoverability is not working.

## Out of scope
- Editing reporting lines, roles, departments, pictures, names or agent descriptions (everything is read-only); creating or removing agents.
- Showing presence, email, phone or mailbox details; people outside the caller's company.
- Group chats or channel creation from the page; video calls from the card.
- Changes to the existing chat people list or picker, or to `GraphBoard` itself.
- Scheduled or emailed exports, and export formats other than PNG and PDF.

## Risk
None of the owner-approval paths (auth, access policy, MFA, secrets, settings, migrations, CI, deployment, deletes). The endpoint stays read-only behind the unchanged `collabAccess` scope; the builder must not change that scope or any authorization code. Review should confirm the response adds only `reportsTo` and `directReports`, stays within the caller's company, and that exports and the chat card show nothing beyond what is on screen.
