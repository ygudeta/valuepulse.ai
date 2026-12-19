# Spreadsheets linked to live warehouse queries that refresh

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/77

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Prepare factory-test sales data in the local Postgres
2. Explorer: open the table and choose Open as linked sheet
3. A notice says who the file is shared with and who will see the stored values
4. The linked range is read-only; cells beside it stay editable
5. Add a formula column, a pivot table and a chart on the linked range
6. Insert 5 rows in the Postgres source (in Docker), then press Refresh
7. The banner shows 365 rows, the formula column and the pivot and chart follow
8. Share the file with two people, then open Insert live data
9. Before linking, the dialog says who the file is shared with; Cancel makes no link
10. Link again with a row limit of 100: the banner says Showing 100 of 365 rows and warns
11. Set an hourly schedule: the banner shows it and the next run
12. Lineage: the source, the query and each refresh with who, whose access, person or agent, rows and result
13. A scheduled run with valid access runs as the owner and updates the sheet
14. The owner's access to the source is removed: the next scheduled run stops with a reason
15. The source table's lineage lists the spreadsheet as a consumer
16. Ana (analyst, editor on the file) refreshes: the run uses her access
17. Bea (no access to the source) presses Refresh: refused, stored values stay

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-spreadsheets-linked-to-live-warehouse-queries-th-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-spreadsheets-linked-to-live-warehouse-queries-th-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-explorer-open-as-linked.png](after/02-explorer-open-as-linked.png)
![03-linked-banner.png](after/03-linked-banner.png)
![03-share-notice.png](after/03-share-notice.png)
![04-typing-in-linked-range-refused-now.png](after/04-typing-in-linked-range-refused-now.png)
![04-typing-in-linked-range-refused.png](after/04-typing-in-linked-range-refused.png)
![05-formula-pivot-chart.png](after/05-formula-pivot-chart.png)
![06-after-refresh-365-rows.png](after/06-after-refresh-365-rows.png)
![07-pivot-total-matches-source.png](after/07-pivot-total-matches-source.png)
![08-insert-live-data-catalog-tables.png](after/08-insert-live-data-catalog-tables.png)
![08-insert-live-data-products.png](after/08-insert-live-data-products.png)
![08-insert-live-data-saved-queries.png](after/08-insert-live-data-saved-queries.png)
![09-cancelled-no-link.png](after/09-cancelled-no-link.png)
![09-share-notice-2-people.png](after/09-share-notice-2-people.png)
![10-cap-showing-100-of-365.png](after/10-cap-showing-100-of-365.png)
![11-schedule-dialog-off-hourly-daily.png](after/11-schedule-dialog-off-hourly-daily.png)
![11-schedule-hourly-next-run.png](after/11-schedule-hourly-next-run.png)
![12-lineage-runs.png](after/12-lineage-runs.png)
![13-scheduled-run-updated-sheet.png](after/13-scheduled-run-updated-sheet.png)
![14-scheduled-run-stopped-no-access.png](after/14-scheduled-run-stopped-no-access.png)
![15-lineage-after-schedule-stop.png](after/15-lineage-after-schedule-stop.png)
![16-ana-refreshed.png](after/16-ana-refreshed.png)
![16-lineage-ana-run.png](after/16-lineage-ana-run.png)
![17-bea-refused.png](after/17-bea-refused.png)
![failure.png](after/failure.png)
