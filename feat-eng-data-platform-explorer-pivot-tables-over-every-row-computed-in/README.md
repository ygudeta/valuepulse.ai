# Explorer: pivot tables over every row, computed in the source

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/62

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Explorer on the Snowflake CUSTOMERS table
2. A small result is pivoted in the browser by DuckDB, with no request to the source
3. Run the whole table with a 1,000 row limit, so most rows stay in the warehouse
4. Choose Pivot beside Results
5. Add Region to Rows, Market segment to Columns and count, sum and average to Values
6. Check the totals against a hand-written GROUP BY on Snowflake
7. Open the Postgres Formula 1 query and run the results table with the same 1,000 row limit
8. Rank in Rows (some results have no rank), with every aggregate in Values
9. The blank rank is its own group, and the grand total equals a hand-written GROUP BY
10. Sort by the sum of points, largest first
11. Show the SQL that ran in the source
12. The read-only check is kept: a write statement as the source is refused, nothing runs
13. Open a cell: the rows behind the grand total of Count of rows
14. Run every result with its race date (a real date column): dates grouped by year, with round inside each year
15. The same dates by quarter
16. Group by month, then back to year for the hand-written comparison
17. Year and round in Rows: subtotals for each year, then collapse and expand groups
18. Race id in Columns: more than 200 values, so a message with the count, the cap and fixes
19. Choose the fix: top 20 and Other
20. An agent changes the layout: the history shows what changed, and one Undo restores the layout
21. Accessibility scan of the Pivot view
22. Export the pivot to XLSX
23. The layout is saved with the query: reload, reopen and run again

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-explorer-pivot-tables-over-every-row-computed-in-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-explorer-pivot-tables-over-every-row-computed-in-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-browser-pivot.png](after/02-browser-pivot.png)
![03-results-limited.png](after/03-results-limited.png)
![04-pivot-empty.png](after/04-pivot-empty.png)
![05-snowflake-pivot.png](after/05-snowflake-pivot.png)
![08-postgres-pivot.png](after/08-postgres-pivot.png)
![09-postgres-blank-and-totals.png](after/09-postgres-blank-and-totals.png)
![10-sorted.png](after/10-sorted.png)
![11-show-sql.png](after/11-show-sql.png)
![13-cell-rows.png](after/13-cell-rows.png)
![14-dates-by-year.png](after/14-dates-by-year.png)
![15-dates-by-quarter.png](after/15-dates-by-quarter.png)
![16-dates-by-month.png](after/16-dates-by-month.png)
![17-collapsed.png](after/17-collapsed.png)
![17-one-expanded.png](after/17-one-expanded.png)
![17-subtotals.png](after/17-subtotals.png)
![18-column-cap.png](after/18-column-cap.png)
![19-cap-fixed.png](after/19-cap-fixed.png)
![20-agent-asking.png](after/20-agent-asking.png)
![20-agent-change-history.png](after/20-agent-change-history.png)
![20-agent-change-undone.png](after/20-agent-change-undone.png)
![22-exported.png](after/22-exported.png)
![23-layout-restored.png](after/23-layout-restored.png)
![failure.png](after/failure.png)
