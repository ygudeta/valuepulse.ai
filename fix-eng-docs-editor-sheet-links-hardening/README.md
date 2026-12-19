# Linked sheets: server-side source validation, owner-only scheduled runs, truly read-only ranges

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/89

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Prepare factory-test data
2. Create a spreadsheet to link
3. Raw SQL in a link request must be refused (the server writes the SQL)
4. FAILED: raw SQL was accepted (HTTP 200): the link was created from client-written SQL

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-sheet-links-hardening-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-sheet-links-hardening-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-workiq-home.png](before/01-workiq-home.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Prepare factory-test data
2. Create a spreadsheet to link
3. Raw SQL in a link request must be refused (the server writes the SQL)
4. Nobody can trigger a scheduled run
5. Share notice says who sees the stored values
6. Link the factory-test table from the spreadsheet (share notice, then Link data)
7. Showing N of M rows warning at a lowered cap
8. Owner sets the schedule to Hourly
9. Unprotect from the sheet's own menu is refused: the linked sheet is locked with a password nobody types
10. Typing inside the linked range is refused before it lands, with a message
11. Refresh keeps the range read-only
12. Server: a save that changes the linked range (a bypassed browser) keeps the stored values
13. The lineage dialog shows the statement the server built (not client text)
14. Share a new spreadsheet with one person and one team
15. Link the table while it has no rows: the notice names 1 person and 1 team
16. A formula column beside the linked range (typed on the sheet)
17. Rows arrive at the source; Refresh fills the formula down to every row
18. A pivot and a chart on the linked sheet
19. The source shrinks; Refresh clears the tail rows and the formula cells beside them
20. The pivot and the chart recalculate after the refresh to fewer rows
21. Another file's link key returns 404 on every endpoint and changes nothing
22. A spreadsheet for Bea (reader), linked and set to Hourly by the owner
23. A12 as the owner: the schedule is due, the source is gone, the stop banner appears without a reload
24. Give Bea (editor) the second spreadsheet for her refresh check
25. Clean up

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-sheet-links-hardening-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-sheet-links-hardening-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-workiq-home.png](after/01-workiq-home.png)
![06-linked-banner.png](after/06-linked-banner.png)
![06-pick-product.png](after/06-pick-product.png)
![06-share-notice.png](after/06-share-notice.png)
![07-cap-warning.png](after/07-cap-warning.png)
![08-schedule-dialog.png](after/08-schedule-dialog.png)
![08-schedule-hourly.png](after/08-schedule-hourly.png)
![09-review-ribbon.png](after/09-review-ribbon.png)
![09-unprotect-asks-password.png](after/09-unprotect-asks-password.png)
![09-unprotect-refused.png](after/09-unprotect-refused.png)
![10-cleared-in-range.png](after/10-cleared-in-range.png)
![10-typed-in-range.png](after/10-typed-in-range.png)
![10-typed-outside-range.png](after/10-typed-outside-range.png)
![10-typing-in-range.png](after/10-typing-in-range.png)
![11-after-refresh.png](after/11-after-refresh.png)
![13-lineage-server-built-sql.png](after/13-lineage-server-built-sql.png)
![15-linked-zero-rows.png](after/15-linked-zero-rows.png)
![15-pick-product.png](after/15-pick-product.png)
![15-share-notice-1-person-1-team.png](after/15-share-notice-1-person-1-team.png)
![16-formula-column-added.png](after/16-formula-column-added.png)
![17-refreshed-formula-filled-down.png](after/17-refreshed-formula-filled-down.png)
![18-pivot-and-chart.png](after/18-pivot-and-chart.png)
![19-refreshed-fewer-rows.png](after/19-refreshed-fewer-rows.png)
![20-file-a-unchanged-after-foreign-calls.png](after/20-file-a-unchanged-after-foreign-calls.png)
![20-pivot-and-chart-after-refresh.png](after/20-pivot-and-chart-after-refresh.png)
![21-file-a-unchanged-after-foreign-calls.png](after/21-file-a-unchanged-after-foreign-calls.png)
![22-pick-product.png](after/22-pick-product.png)
![22-reader-file-hourly.png](after/22-reader-file-hourly.png)
![22-reader-file-share-notice.png](after/22-reader-file-share-notice.png)
![23-owner-before-stop.png](after/23-owner-before-stop.png)
![23-owner-file-share-notice.png](after/23-owner-file-share-notice.png)
![23-owner-stop-banner.png](after/23-owner-stop-banner.png)
![23-pick-product.png](after/23-pick-product.png)
![failure.png](after/failure.png)
