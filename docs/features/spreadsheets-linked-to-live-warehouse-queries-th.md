# Spreadsheets linked to live warehouse queries that refresh

## User need
A finance analyst who models in a spreadsheet needs the sheet to hold live warehouse numbers that stay current, without pasting a one-off copy that goes stale. They keep their own formulas, pivots and charts on top, and need to trust the totals.

## Journey
Flow diagram: `.factory/diagrams/user-flow.png`. Screens and mockups: `.factory/cuj/cuj.md`.
1. In Explorer, run or open a saved query (or a catalog table) and choose **Open as linked sheet**. Or, in a WorkIQ sheet, choose **Insert live data** and pick a saved query or catalog table.
2. A notice states: "This file is shared with N people / teams. They will see the stored values even if they cannot read the source", with a link to the share list. The user chooses **Link data**.
3. The range loads read-only. A banner names the source, row count and last refresh time.
4. The analyst adds formula columns beside the range, plus a pivot and a chart. Formula columns fill down to every row of the range.
5. New rows land in the source. The analyst chooses **Refresh**. The range is replaced, formula columns extend to the new rows, and pivots, charts and totals recalculate. The banner shows the new row count and time.
6. Optionally the owner sets a schedule: hourly or daily.
7. If the source has more rows than the cap, the banner warns "Showing N of M rows" and says totals cover only the rows shown.
8. If a refresh cannot run because access is lost, it stops, keeps the stored values, and the banner names the reason and who can fix it.
Expected at the end: a sheet whose numbers match the source after each refresh, with working formulas, and plain messages whenever something limits or stops it.

## Rules
- Manual refresh runs with the refresher's permissions. Scheduled refresh runs with the schedule owner's permissions.
- The linked range is read-only. Cells outside it are editable.
- The row cap never truncates silently.
- Every link and refresh records lineage: source, query text, who refreshed, whose permissions were used, whether a person or an agent did it, row count, time, result.

## How this beats the market
1. **Formulas survive refresh.** Formula columns next to the range extend to new rows on every refresh, and are never deleted.
2. **Honest limits.** The banner shows source, rows, last refresh and "N of M rows" with a plain-words warning at the cap.
3. **Sharing warning before linking.** The user sees who the file is shared with and that they will see stored values.
4. **Failures are visible.** A stopped schedule says why and who can fix it, in the sheet, rather than looking healthy.
5. **Lineage in the sheet.** Editors can see the query, the refresher, whose permissions were used and whether a person or an AI agent did it, not only warehouse admins.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (items A1–A12). Each is shown on app slot 4 with a local Postgres query, the owner token, `--session`, and `--as 13` (Bea Business, no source access) / `--as 15` (Ana Analyst).

## Metric
Share of linked sheets refreshed at least once after creation, and the number of "Save to WorkIQ" copies later replaced by a linked sheet. Secondary: scheduled refreshes that stop with a named reason, as a share of all stopped schedules (target: all of them).

## Out of scope
- Write-back from the sheet to the warehouse (input tables cover that).
- Snowflake-specific testing (optional; the tested source is local Postgres).
- Sub-hourly schedules.
- Editing the query from inside the sheet.

## Risk
- Scheduled credential use: a schedule runs with the owner's stored access, so the owner must approve.
- Possibly an additive migration (a new table for links, schedules and refresh runs). If it only adds tables, `tools/migration-check.py` can pass it.
- No auth policy, settings, CI or deletes expected. Refresh replaces only the linked range.
