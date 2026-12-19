# Linked sheets hardening: server-built source, owner-only scheduled runs, truly read-only ranges

Follow-up to "Spreadsheets linked to live warehouse queries that refresh" (`spreadsheets-linked-to-live-warehouse-queries-th.md`). That feature merged with open review findings. This change fixes them; it adds no new feature and keeps the screens familiar.

## User need
A finance analyst who links a sheet range to a warehouse query needs to trust that: nobody can use a link to read data they could not otherwise read; only the person who owns a schedule can make it run; the linked numbers cannot be typed over; and a schedule that loses access says so in the sheet instead of looking healthy. The people the file is shared with need an honest account of who will see the stored values.

## Journey (reproduces the bugs, then shows them gone)
Test data: `tools/factory-test-data.mjs` (table `factory_test.public.factory_test_daily_sales`, product "factory-test Recent Sales"). Never the BIRD sample databases. Users: owner token, `--session`, `--as 13` (Bea Business, cannot read the factory-test source), `--as 15` (Ana Analyst, can read it).

1. **Raw SQL (bug).** As Bea, `POST /workiq/files/{id}/links` with her own file, a table id she can read, and SQL that names a table she cannot read. Before: the link is created, because the guard looks at the SQL text and the SQL is run as given. After: the request carries no SQL at all; it is refused (400) if it does, and a source she cannot read is refused (403) with the plain-words reason.
2. **Link from the UI.** As the owner, in a WorkIQ sheet choose **Insert live data**, pick the saved query or the catalog table "factory-test Recent Sales", read the share notice, choose **Link data**. The range loads with a banner (source, row count, time).
3. **Typing in the range (bug).** Click a cell inside the range and type; try inserting a row or column, deleting a row, and clearing cells inside it. Before: inserts and format changes are allowed and Unprotect is one click. After: each is refused with a message; cells outside the range are still editable.
4. **Formula columns.** Add a formula column beside the range (e.g. `=D2*2`). Add rows to the source and **Refresh**. The formula extends to every new row. Also link a query that returns zero rows, add a formula column, then refresh after rows arrive: the formula fills down to all rows.
5. **Fewer rows.** Refresh when the source now returns fewer rows: rows beyond the new extent are cleared, formula cells beside them too, no stale values remain.
6. **Someone else's scheduled run (bug).** The owner sets Hourly. As Ana (editor on the file) call `POST .../links/{key}/run-scheduled`. Before: the endpoint exists. After: it is gone (404/405); only the scheduler runs scheduled turns. A link key from a different file used under this file's route returns 404 on every links endpoint.
7. **Access lost.** Remove the owner's read access to the source (or drop the source) and let the scheduler's turn come due. The schedule stops; the banner, for the owner and for a reader who has the sheet open, shows the stop reason and who can fix it within one polling interval, without a reload.
8. **Share notice.** On a file shared with one person and one team the notice reads "shared with 1 person and 1 team"; on an unshared file it says it is not shared with anyone. Either way it states that people who can open the file see the stored values even if they cannot read the source.

## Rules (what must be true after the fix)
1. **The server never runs client-supplied SQL for a link.** `CreateAsync` accepts a source kind plus a **saved-query id** or a **catalog table id** (plus sheet, name and row cap). The server loads the saved query's SQL, or builds a plain `SELECT` of the table's columns, itself. Any `sql` in the payload is rejected, not ignored. The stored SQL is always the server-built text.
2. **Same access checks as Explorer.** The table guard (`repositoryQuery`) and the query guard run on the server-built SQL, as the refresher on manual refresh and as the schedule owner on a scheduled run. The identity is established for the query itself, not only the pre-check: the run happens inside the scope that holds that user's principal, so the repository path sees the refresher or the owner, never an ambient or service identity. A saved query is only usable if the person can open it under the saved-query rules.
3. **Read-only SQL.** The server-built statement is a single SELECT. The count used for "N of M rows" is built from the server-built SQL only, and goes through the same read-only path.
4. **Scheduled runs belong to the scheduler.** The `run-scheduled` endpoint is removed. `RunScheduledAsync` is called only by `SheetLinkWorker`. Every links endpoint checks that the link belongs to the file in the route (and company).
5. **Failures that mean the source or access is gone stop the schedule.** On a scheduled run: access refused, source or table missing, saved query deleted or no longer readable, owner inactive or no longer an editor, or a source error that is not transient, all stop the schedule with `stopReason` and `stopFix` (stored values unchanged, a run of result `stopped`). Any other failure counts as a failed run; after 3 failed runs in a row the schedule also stops with the reason "failed 3 times in a row" and the last message. It never retries forever. A successful run resets the count. Setting the schedule again clears a stop.
6. **The linked range is really read-only.** The sheet is protected with every edit option off inside the range (no typing, inserting, deleting, clearing, formatting; no Unprotect without the file's edit rights being re-checked), cells outside the range remain unlocked, and the range's own refresh is the only thing that writes it (refresh unprotects and re-protects around the write). Added formula columns, pivots and charts outside the range keep working and extend on refresh.
   *How:* the sheet is protected with a per-file lock key as its password (`GET /workiq/files/{id}/links/lock`, editors only, checked on every call). The sheet's own Unprotect asks for a password nobody types, so the engine refuses it, and every edit inside the range is refused before it lands. On the server, every save of the file writes the linked ranges back from the stored values and puts the key's protection back if a save arrives without it (`SheetLinkSaveGuard`), so a bypassed browser cannot change the linked numbers either.
7. **Row extent is right in every case**: more rows, fewer rows (clear the tail, formulas included), and a range that had zero rows (formula template taken from the first populated refresh, filled down to all rows).
8. **Stops are visible straight away.** After a scheduled run the sheet's link list is refreshed on a short poll for editors and readers alike; a stopped schedule shows `stopReason` and `stopFix` in the banner within one interval, and the poll is cheap (one list call).
9. **Share notice counts accurately.** People and teams counted from the full access list (direct, inherited from the folder, and team shares), each person once, the owner excluded, teams counted as teams (not their members). The copy says the stored values are visible to everyone who can open the file even if they cannot read the source, including when the count is zero.

## How this beats the market
1. **No SQL smuggling through a link.** The sheet can only link what the person could already open in Explorer; the server writes the query.
2. **Schedules run only as their owner, and say so.** Nobody else can trigger a run, and every run records whose permissions it used.
3. **Locked means locked.** The linked range refuses typing, inserts and deletes, while the analyst's own formulas beside it stay free.
4. **A failing schedule never looks healthy.** It stops with a plain reason and a fix, for everyone viewing the sheet.
5. **Honest sharing notice.** It names how many people and teams will see stored values, and that this holds even without source access.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1 to A16).

## Metric
Zero links whose stored SQL is not server-built (a count over `SheetLink` documents); every stopped schedule has a stop reason; refused attempts (400/403 on create, run-scheduled by non-scheduler) recorded in the run log.

## Out of scope
- New link sources, sub-hourly schedules, write-back, editing the query inside the sheet.
- Redesigning the banner or the Insert live data dialog.
- Migrating existing link documents' SQL (existing links are re-resolved from their saved query or table on the next run; those that cannot be are stopped with a reason).
- Snowflake testing.

## Risk
- Touches access checks for data queries (table and query guards, running as the refresher or owner): **owner approval needed**.
- No database migration expected (link documents live in the graph store; the payload shape and a failure counter field change). If a relational migration appears, it must be additive only.
- No auth policy, settings, CI or deletes of user data.
