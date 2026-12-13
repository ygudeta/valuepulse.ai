# Every number in an answer or dashboard shows where it came from

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/23

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. PulseBI: a number widget shows its source
2. PulseBI: View SQL opens from the popover
3. PulseBI: pick a departure airport; the popover lists the new filter
4. PulseBI: View SQL after filtering says whether the SQL holds the picked filter
5. PulseBI: a measure cell of a table widget shows its source
6. PulseBI: pick a board filter; the table cell's popover lists it
7. Keyboard on a board: focus the number, Tab to View SQL, Enter; Escape returns focus
8. A board at 375 px: tap opens the popover inside the screen, tap outside closes it
9. At 375 px the SQL dialog stays on screen with its close button
10. Open PulseIQ and ask how many flights were cancelled in 2025
11. The KPI tile shows the number, not clipped
12. Hover the number: product, table, filters, metric and row count
13. Automated accessibility check (WCAG 2.1 AA) on the answer and on the open popover
14. Open View SQL from the popover
15. Open Lineage from the popover
16. Keyboard: focus the number, Tab to View SQL and press Enter
17. Keyboard: Tab to Lineage and press Enter
18. Keyboard: Escape closes the popover and returns focus to the number
19. Ask for the top 5 airports: a number in the summary text shows its source
20. Table: the measure cell shows its source; airport cells have none
21. Narrow screen (375 px): tap opens the popover inside the screen, tap outside closes it

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-ai-agents-traceable-numbers-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-ai-agents-traceable-numbers-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-bi-popover.png](after/01-bi-popover.png)
![01-integrations.png](after/01-integrations.png)
![02-bi-lineage.png](after/02-bi-lineage.png)
![02-bi-sql.png](after/02-bi-sql.png)
![02-detail.png](after/02-detail.png)
![03-bi-filtered-popover.png](after/03-bi-filtered-popover.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![04-bi-cell-popover.png](after/04-bi-cell-popover.png)
![04-bi-filtered-sql.png](after/04-bi-filtered-sql.png)
![04-channel.png](after/04-channel.png)
![05-bi-cell-filtered-popover.png](after/05-bi-cell-filtered-popover.png)
![05-bi-cell-popover.png](after/05-bi-cell-popover.png)
![05-bi-keyboard-closed.png](after/05-bi-keyboard-closed.png)
![05-bi-keyboard-sql-open.png](after/05-bi-keyboard-sql-open.png)
![05-bi-keyboard-view-sql.png](after/05-bi-keyboard-view-sql.png)
![05-bi-table-after-filter.png](after/05-bi-table-after-filter.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![06-bi-cell-filtered-popover.png](after/06-bi-cell-filtered-popover.png)
![06-bi-keyboard-closed.png](after/06-bi-keyboard-closed.png)
![06-bi-keyboard-sql-open.png](after/06-bi-keyboard-sql-open.png)
![06-bi-keyboard-view-sql.png](after/06-bi-keyboard-view-sql.png)
![06-bi-narrow.png](after/06-bi-narrow.png)
![06-removed.png](after/06-removed.png)
![07-bi-keyboard-closed.png](after/07-bi-keyboard-closed.png)
![07-bi-keyboard-sql-open.png](after/07-bi-keyboard-sql-open.png)
![07-bi-keyboard-view-sql.png](after/07-bi-keyboard-view-sql.png)
![07-bi-narrow-sql.png](after/07-bi-narrow-sql.png)
![07-bi-narrow.png](after/07-bi-narrow.png)
![08-bi-narrow-sql.png](after/08-bi-narrow-sql.png)
![08-bi-narrow.png](after/08-bi-narrow.png)
![08-kpi.png](after/08-kpi.png)
![09-bi-narrow-sql.png](after/09-bi-narrow-sql.png)
![09-kpi.png](after/09-kpi.png)
![09-popover.png](after/09-popover.png)
![10-kpi.png](after/10-kpi.png)
![10-popover.png](after/10-popover.png)
![10-sql.png](after/10-sql.png)
![11-kpi.png](after/11-kpi.png)
![11-lineage.png](after/11-lineage.png)
![11-popover.png](after/11-popover.png)
![11-sql.png](after/11-sql.png)
![12-keyboard-sql-open.png](after/12-keyboard-sql-open.png)
![12-keyboard-view-sql.png](after/12-keyboard-view-sql.png)
![12-lineage.png](after/12-lineage.png)
![12-popover.png](after/12-popover.png)
![12-sql.png](after/12-sql.png)
![13-keyboard-lineage-open.png](after/13-keyboard-lineage-open.png)
![13-keyboard-sql-open.png](after/13-keyboard-sql-open.png)
![13-keyboard-view-sql.png](after/13-keyboard-view-sql.png)
![13-lineage.png](after/13-lineage.png)
![13-sql.png](after/13-sql.png)
![14-closed.png](after/14-closed.png)
![14-keyboard-lineage-open.png](after/14-keyboard-lineage-open.png)
![14-keyboard-sql-open.png](after/14-keyboard-sql-open.png)
![14-keyboard-view-sql.png](after/14-keyboard-view-sql.png)
![14-lineage.png](after/14-lineage.png)
![14-sql.png](after/14-sql.png)
![15-closed.png](after/15-closed.png)
![15-keyboard-lineage-open.png](after/15-keyboard-lineage-open.png)
![15-keyboard-sql-open.png](after/15-keyboard-sql-open.png)
![15-keyboard-view-sql.png](after/15-keyboard-view-sql.png)
![15-lineage.png](after/15-lineage.png)
![15-text-popover.png](after/15-text-popover.png)
![16-cell-popover.png](after/16-cell-popover.png)
![16-closed.png](after/16-closed.png)
![16-keyboard-lineage-open.png](after/16-keyboard-lineage-open.png)
![16-keyboard-sql-open.png](after/16-keyboard-sql-open.png)
![16-keyboard-view-sql.png](after/16-keyboard-view-sql.png)
![16-text-popover.png](after/16-text-popover.png)
![17-cell-popover.png](after/17-cell-popover.png)
![17-closed.png](after/17-closed.png)
![17-keyboard-lineage-open.png](after/17-keyboard-lineage-open.png)
![17-narrow-before-tap.png](after/17-narrow-before-tap.png)
![17-narrow.png](after/17-narrow.png)
![17-text-popover.png](after/17-text-popover.png)
![18-cell-popover.png](after/18-cell-popover.png)
![18-closed.png](after/18-closed.png)
![18-narrow-before-tap.png](after/18-narrow-before-tap.png)
![18-narrow.png](after/18-narrow.png)
![18-text-popover.png](after/18-text-popover.png)
![19-cell-popover.png](after/19-cell-popover.png)
![19-narrow-before-tap.png](after/19-narrow-before-tap.png)
![19-narrow.png](after/19-narrow.png)
![19-text-popover.png](after/19-text-popover.png)
![20-cell-popover.png](after/20-cell-popover.png)
![20-narrow-before-tap.png](after/20-narrow-before-tap.png)
![20-narrow.png](after/20-narrow.png)
![21-narrow-before-tap.png](after/21-narrow-before-tap.png)
![21-narrow.png](after/21-narrow.png)
![failure.png](after/failure.png)
