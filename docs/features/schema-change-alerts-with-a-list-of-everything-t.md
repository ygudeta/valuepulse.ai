# Schema change alerts with a list of everything that will break

## User need
A data steward or product owner needs to know, before a report breaks, when a source table changed: a column was added, removed or retyped, or a table was dropped. They need to see which tables, data products, KPIs, semantic models, boards and documents are affected, who owns each, and to record that the change has been reviewed. They also want to ask "what if this column changes?" before making a change.

Market research: `.factory/intel-A21-market.md`. Lineage and usage already exist (`GET /lineage/usage`, `LineageUsageController`, `AssetLinksService`); drift detection and impact analysis do not.

## How this beats the market
1. **Breaking or safe, stated for every change.** Removed column, retyped column (except a safe widening) and dropped table are *breaking*; added column and widening are *safe*. Owners see the verdict, not only a diff.
2. **One impact list across everything.** Tables, data products, KPIs, semantic models, boards and documents in one list, each with its owner.
3. **Only what you can open.** The list is filtered to items the viewer may open. Hidden items are shown as a count, with no names.
4. **A failed refresh is "unknown", never "deleted".** If the metadata refresh fails or returns partial or empty results, the last good snapshot stays, the refresh is shown as failed, and no removals are reported.
5. **One change record for people and agents.** The owner is notified in CollabIQ with the impact attached. The owner can mark the change reviewed, and the review is kept with the change history and user-written descriptions. "What if this column changes" works in the UI and for PulseIQ, using the same impact engine and the asker's permissions.

## Journey
1. A steward opens a table in the Repository (Explorer), and the table's **Changes** tab shows "No changes yet".
2. The source table is altered (column added, one removed, one retyped). The steward presses **Refresh metadata** (or the scheduled refresh runs).
3. A new snapshot is stored next to the previous one. The **Changes** tab lists each difference: added (safe), removed (breaking), retyped (breaking, or safe if widened), and for a dropped table, "table dropped" (breaking).
4. The **Impact** section under the changes lists affected tables, data products, KPIs, semantic models, boards and documents, each with its owner and the column that causes it. Items the viewer cannot open are not named; a line says "N more items you can't open".
5. Each owner gets a CollabIQ message with the table, the breaking and safe counts and a link to the change.
6. An owner opens the change and presses **Mark reviewed**. The status, who and when show on the Changes tab and stay in history.
7. Any time, the steward picks a column and presses **What if this column changes** (choose: remove, retype, rename). The same impact list shows, with nothing changed and no snapshot written.
8. If a refresh fails (connection error, empty result), the Changes tab shows "Last refresh failed, showing the last good snapshot" and no removals.

Expected at the end: differences with labels, a permission-filtered impact list with owners, a reviewed status, and descriptions and history intact.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. Test data: factory-test tables, a view and a board in local Postgres, altered, refreshed, then removed.

## Metric
Share of breaking changes with the owner notified and a review recorded; count of dashboards reported broken that had an earlier alert; time from a change to its review.

## Out of scope
Auto-fixing SQL or boards; blocking changes in the source database; column-level lineage that does not already exist (impact uses the lineage we have, at table level plus column references found in views, KPIs, semantic models and board queries); email or chat tools other than CollabIQ.

## Risk
Expected: none to approval-listed paths. A new table for snapshots and change records would be an additive migration, which `tools/migration-check.py` can approve. Existing tables, auth and settings are not changed. If the builder finds a migration that changes an existing table, write a Ruling.
