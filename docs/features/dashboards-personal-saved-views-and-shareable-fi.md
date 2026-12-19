# Dashboards: personal saved views and shareable filtered links

Ticket A41. Market notes: `.factory/intel-A41-market.md` (local). CUJs: `.factory/cuj/cuj.md`. Needs: the cross-filter ticket (A4, click any mark to filter the whole board) and drill-down (levels) to be merged, because a view stores their state.

## User need
A regular board viewer sets the same filters, page and drill level on every visit. They want to save that state under a name, make it their default, send a link that opens the board in that state, and pick a saved view when they create a subscription or an alert.

## Journey
1. Open a board (demo data) as a viewer. Set filters (including marks picked by click), switch page, drill to a level.
2. Open the "Views" menu in the board header and choose "Save view…". Type a name, optionally tick "Open this view by default", Save. The view appears in the menu and the board header shows its name.
3. Save a second view with different state. Make one the default. Reload the board: the default view is applied and named in the header; a "Reset to board default" action clears it.
4. Choose "Copy link". The link carries only the board state (page, filters, drill level) and the notice "Opens with the recipient's own access" is shown next to it.
5. A colleague opens the link. With board access, the state is applied with their own access (rows they may not see stay hidden). Without board access, they see a plain "no access" page that does not reveal the board name, widgets or filters.
6. If the view or link names a widget that was removed or a filter value that no longer exists, the rest of the state is applied and a short notice lists what was ignored.
7. In the Views menu: Rename, Delete (confirmation), Make default, Reset to board default. A view is visible only to its creator.
8. When creating a subscription or an alert on the board, choose "Saved view" (default: current board state). The delivery uses that view's filters. Deleting a view in use asks first, names the subscriptions and alerts that use it, and then those fall back to the board default state (they are kept, not deleted).
9. Everything above works by keyboard and is announced by screen readers, on small screens too.

Expected at the end: a viewer returns to their usual board state in one step, can share it safely, and can base deliveries on it.

## How this beats the market
1. Opening a view or link tells you in a short plain notice what was ignored (removed widgets, stale filter values) while the rest still applies; other products show an empty visual, an error or drop the filter silently.
2. A link carries only board state and says so: it always opens with the viewer's own access, and a person without access sees a page that reveals nothing about the board.
3. Subscriptions and alerts both offer a saved-view picker; deleting a view in use names what depends on it and keeps those items running on the board default.
4. Save, rename, delete, default and reset are fully keyboard and screen-reader operable, with a tested small-screen flow.
5. Follow-up (not in this ticket): PulseIQ applies or proposes a saved view under the user's own access and shows an "applied view: <name>" chip.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1 to A16).

## Design notes
- A view stores: board id, name, creator, is-default flag, page, filter values (including cross-filter marks), drill level. Never data values from query results, never access information.
- Ownership: only the creator can read, rename, delete or apply it through the API; other users get "not found".
- A link encodes the same state in the board URL (no view id, no secrets). Access is checked by the normal board permission on open.
- Applying state validates each part against the current board and the viewer's access; invalid parts are dropped and listed in the notice.
- Subscriptions and alerts store a view reference; delivery resolves the view at send time and falls back to the board default if it is gone.
- Reuse the board filter pipeline (`BIWidgetsFilter.tsx`, `BIBoardView.tsx`) and the deliveries dialog (`BIBoardDeliveries.tsx`).

## Metric
Share of weekly board viewers with at least one saved view (target: a quarter of repeat viewers), and the share of board opens that start from a default view or link.

## Out of scope
Public links; changing the board itself for other people; sharing a view as an object to others; agent-applied views (follow-up).

## Risk
none expected. New table for views would need a migration: if so it is additive (new table only) and falls under Atlas's approval rule; if it needs more than that, a Ruling is written.
