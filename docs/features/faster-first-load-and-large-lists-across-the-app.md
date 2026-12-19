# Faster first load and large lists across the app

## User need
Everyone who opens ValuePulse, including people on a slow laptop or a slow network, needs the app to become usable quickly and to stay responsive on screens with many rows. Today the home page downloads script for features the user has not opened (rich-text editor, code editor, charts, grid), and some list screens request and draw every row at once. The job to be done: open the app cold, get to work in products, the work board, the audit log, chat and jobs without waiting, and without the page freezing on long lists.

## How this beats the market
1. Heavy parts (editors, charts, grid) arrive only on the screen that uses them, so the home page carries only what the home page shows.
2. Every list asks the server for one page (or a visible window) at a time; nothing loads "everything".
3. Long lists draw only the rows on screen but stay fully usable by keyboard and screen reader (correct row counts and positions announced, focus never lost).
4. The improvement is measured, not claimed: one repeatable script gives the same numbers before and after on the same quiet slot.
5. No visual change: users see the same screens, only sooner.

## Journey (reproduces the problem)
Measurement is run twice with the same script, on a production build, on the same quiet slot (no other bot using it), same demo data, same throttling profile (slow network + CPU slowdown). Use demo data only.
1. Build the frontend for production and serve it on the slot.
2. Open the app cold (empty cache) on the home page. Record: JavaScript transferred (bytes, compressed), time to interactive, and the slowest API calls.
3. Open Products. Scroll the list to the end.
4. Open the Work board. Scroll a long column / list.
5. Open the Audit log. Scroll to the end.
6. Open Chat. Open a long conversation and scroll up.
7. Open Jobs. Scroll the list.
8. Each step records the API requests made: URL, page size/limit, rows returned, duration, rows drawn in the page.
Expected at the end (bug gone): home page script is at least 30% smaller than the "before" number; no list request is unbounded; long lists draw only a window of rows; every screen looks the same as before.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 a repeatable measurement script exists in the repo, and "before" results (from main) are saved.
- A2 home page script transferred is at least 30% less than "before".
- A3 heavy libraries (rich-text editor, code editor, charts, grid) are not in the home page's initial script; each loads when its screen or feature is first opened.
- A4 no list request on the journey screens is unbounded (each has a page size or limit; the server enforces a maximum).
- A5 long lists draw a window of rows and load further pages as the user scrolls or pages.
- A6 keyboard and screen-reader behaviour of paged/virtualised lists is correct.
- A7 each journey screen looks and works the same; loading shows a clear, accessible placeholder.
- A8 existing tests stay green; new tests cover paging and lazy loading.

## Metric
Home page script transferred (target: down by at least 30%), time to interactive on the throttled profile (down, never up), count of list requests without a limit (target 0), slowest API call per screen (reported, not worse than before).

## Out of scope
Server configuration (deploy/, Caddy, Program.cs); changes to existing tables or migrations; visual redesign; new features on the listed screens; tuning of slow queries beyond adding a page limit.

## Risk
None expected. If a fix would need a path that needs owner approval (settings, Program.cs, migrations, CI), stop and write a Ruling instead of changing it.
