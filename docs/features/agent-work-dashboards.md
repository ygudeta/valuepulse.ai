# Agent work dashboards

## User need
A team lead or data leader in a company where people and AI agents work side by side needs to see what each agent produced, and how much each team finished and how well, from numbers they can trace to the records behind them.

Market research: `.factory/intel-W4-market.md` (local). Critical user journeys with screen grabs: `.factory/cuj/cuj.md`.

## Dependency (build order)
This feature reads the work tracker specified in `docs/features/work-tracker.md`: projects, items, history, links and the `work:read` permission. The tracker is **not on `main` yet**. Build starts only after it is merged. This feature does not create a second tracker.

## How this beats the market
1. **All of an agent's output in one place:** items, documents, recordings, pull requests and recent activity on one profile, each linked to its source.
2. **Shared credit without double counting:** every completed item shows who asked, who did it and who reviewed it, and counts once.
3. **Every number opens its items,** filterable by agent role or team, agent and week.
4. **Quality and human load beside throughput:** first-time review pass rate and median wait for review.
5. **Honest cost:** cost per item always shows how many items have a recorded cost. Missing cost is never zero.

## Screens
**Agent profile** `/agents/{userId}` (accounts of kind `service` whose name ends with `(AI agent)`; any other id shows "Agent not found"). Reached from Integrations ("View work"), the dashboard and agent names on work items. Header: name, "AI agent" badge, agent role. Period: 7, 30 (default), 90 days, All time. Tiles and lists: Completed, In progress (now; In progress and In review), Documents, Recordings, Pull requests, Cost per item, Recent activity (latest 20).

**Agent work** `/bi/agent-work`, a built-in dashboard pinned in PulseBI. Filters: Team, Who (all, agents, people), Agent, Period (last 4, 8 default, 12 weeks). Filters are kept in the URL. Tiles: items completed, median cycle time, first-time review pass rate, median wait for review, cost per item. A completed-per-week chart by team with a table view, a by-team table and a by-agent table (A to Z).

## Definitions
| Term | Meaning |
|---|---|
| Completed | Item is Done now and not deleted. Completion time is its last move to Done. A reopened item does not count until Done again. |
| Asked by / Done by / Reviewed by | Creator / assignee at the last move to Done / whoever made that move, shown only if it was from In review. |
| Team | An agent's agent role; a person's department; otherwise "No team". An item counts for the team of "Done by". |
| Week | Monday 00:00 UTC to the next Monday. |
| Cycle time | First move to In progress until completion, median. Items never In progress are excluded and the count used is shown. |
| First-time review pass | Of completed items that were In review, the share never moved from In review back to In progress or Backlog. |
| Wait for review | Time from entering In review to leaving it, median over all such stays of the completed items. |
| Cost per item | Sum of recorded item cost divided by the number of completed items that have one, with "recorded for X of Y". |
| Documents | WorkIQ files created by the agent that the viewer may open. |
| Recordings | Evidence links on the agent's items, plus CollabIQ recordings the agent created that the viewer may open. |
| Pull requests | Pull request links on items where the agent is assignee. "Merged" only when a merge date was recorded, with who recorded it. |

Empty values read "Not recorded" or "No data", not 0.

## Data additions to the tracker
Two optional fields: **cost (USD, zero or more)** on a work item and **merged date** on a pull request link. Both are set through the tracker's REST and MCP updates under its existing permission rules, and each change is written to item history. There is no connection to a code host, so a merge date is a recorded statement and is labelled with its author.

## Journey
1. Sign in as the owner. Demo data: agent Synapse with role `Agent · Engineering` (create it in Integrations if missing), completed and in-progress items assigned to it, one WorkIQ document created with its credential.
2. Open Access management, Integrations; choose "View work" on Synapse. See its completed items and documents.
3. Open PulseBI; open "Agent work"; set Team to `Agent · Engineering`.
4. Choose the "Items completed" number; the matching items are listed; open one.

Expected at the end: the filtered numbers equal the listed items.

## Access and privacy
- Both screens and their APIs need `work:read` and are scoped to the company. Documents and recordings follow their own sharing rules; hidden ones are neither listed nor counted.
- No ranking of named people: there is no per-person table or per-person filter. People's names appear only on item rows the viewer can already read.
- Recent activity comes from item history, documents and recordings, not from sign-in or token events.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1 to A14).

## Metric
Share of weekly viewers of "Agent work" or an agent profile who open at least one underlying item (target 40%); share of completed agent items with a recorded cost (target 60%).

## Out of scope
A person profile; code host integration or automatic merge detection; linking AI model spend to items automatically; custom charts, export or scheduled delivery of this dashboard; querying this data from the warehouse or the semantic layer; alerts.

## Rulings
- Build after the work tracker, do not duplicate it · one source of truth · this ticket waits.
- "Agent work" is a built-in dashboard over application data, not a warehouse board · tracker data is not in a connected warehouse · it cannot be edited with the dashboard editor.
- Cost and merge date are recorded fields · neither exists today · coverage may be low.
- Team is agent role or department · the tracker has no team field · counts move if someone changes department.
- Built: cost and merge date are recorded as item history entries, not as new columns · the migration could not be generated in the build session, and the history already is the record of who set what · reads scan history; moving to columns later needs a migration and a backfill from it.
- Built: "View work" is on Access management, Agents (not Integrations) · AI agents are managed there on main and Integrations no longer lists them · the journey and A1 name the old place.
- Built: "Done by" is rebuilt from the assignee names in history · history stores names, not ids · two accounts with one name could be confused after a reassignment.

## Risk
Owner approval required: **database migration** (two nullable columns), **access policy** (new read endpoints and visibility rules), **MCP** tool inputs.
