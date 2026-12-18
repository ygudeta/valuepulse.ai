# Explorer: pivot tables over every row, computed in the source

## User need
An analyst with a query result wants to cross-tabulate it (rows, columns, values) with subtotals and grand totals, and trust that the numbers cover every row of the source, not only the rows loaded in the browser. Today the results grid groups and calculates but cannot pivot.

## Journey
1. Run a query in Explorer. Choose **Pivot** beside Results.
2. A scope line says where it is computed and over how many rows ("Computed in the source on all N rows" or "in the browser on the N loaded rows"), with a link to show the SQL.
3. Drag fields to **Rows**, **Columns** and **Values**. Per value choose sum, count, distinct count, average, min or max. Date fields can be grouped by year, quarter or month.
4. The table shows subtotals for each outer row group and a grand total row and column. Expand or collapse groups. Sort by any value or total.
5. Open a cell to see the underlying rows in a drawer.
6. If a column field has more distinct values than the cap (200), a message gives the count, the cap, why, and one-click fixes.
7. Save the query: the layout is saved with it and applies again on re-run. Export to XLSX.
Expected at the end: a pivot whose totals equal a hand-written GROUP BY on the same data.

## How it computes
- Rows fully loaded in the browser: DuckDB in the browser (the engine the grid already uses).
- Result larger than the row limit (warehouse mode): the pivot is translated to the source's dialect through the existing grid-query translation (`repository/{id}/query/grid`) and runs in the source on all rows. The read-only check stays on; a non-read-only statement is refused with the existing message.
- Subtotals and grand totals are computed from the raw rows, never summed from visible cells (so distinct count, average, min and max totals are right). Nulls are kept: a null group value shows as "(blank)", null measures are ignored by sum/avg/min/max and not counted by count of a column.

## How this beats the market
1. **Honest scope.** Every pivot says whether it covers all rows in the source or only the loaded rows, and can show the read-only-checked SQL.
2. **A cap that helps.** When the column cap is hit, the message says how many values there are, why the cap exists, and offers top N plus Other, move to Rows, or filter.
3. **Totals that never disagree.** Totals come from the source's raw rows; a filtered measure is labelled so totals and cells cannot quietly differ.
4. **Real XLSX and a saved layout.** Export keeps nesting, subtotals, grand totals and collapsed state; the layout saves with the query so re-runs and exports match.
5. **People and agents on one layout.** Agent edits to the pivot appear as a diff in the layout history and can be undone in one step; the table is fully labelled and keyboard-operable, and the cell-to-rows drawer works for everyone.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (items P1 to P17).

## Metric
Share of Explorer sessions with a result that open Pivot; share of pivots run in the source on all rows; share of cap messages followed by a fix (not an abandoned pivot); pivots exported to XLSX.

## Out of scope
Calculated fields inside the pivot; charts from a pivot; percent-of-total and custom subtotal formulas; Excel-native PivotTable objects (the XLSX is a formatted table).

## Risk
none (frontend and the existing grid query endpoint; no auth, access, settings, migration or CI paths). The pivot SQL must go through the existing read-only check; the layout is stored with the query's existing saved grid steps, so no migration.
