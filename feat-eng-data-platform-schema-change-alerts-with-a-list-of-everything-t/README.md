# Schema change alerts with a list of everything that will break

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/86

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the table's Changes tab before anything changed
2. Alter the source table: add a column, drop a column, change a type
3. Each change is labelled Breaking or Safe
4. Impact: what will break, with owners
5. The table's owner gets a CollabIQ message: table name, breaking and safe counts, a link
6. History keeps both snapshots; the description a person wrote is still there
7. The owner marks the change reviewed
8. What if this column changes: remove amount, nothing is stored
9. Owner: what-if endpoint and PulseIQ question list everything, board by name
10. Grant Bea Business read access to this table only (table permission: repositoryDetailsRead)
11. As Bea: search for the table
12. Bea: ask PulseIQ the same question
13. As Ana: search for the table
14. Ana: the Impact list names only what they can open and counts the rest
15. Ana: What if remove amount (same filter)
16. Ana: ask PulseIQ the same question
17. A widening type change is Safe
18. A refresh that fails keeps the last good snapshot and reports no removals
19. A dropped table is labelled Breaking
20. Cleanup: the factory-test tables, view and board are removed

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-schema-change-alerts-with-a-list-of-everything-t-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-schema-change-alerts-with-a-list-of-everything-t-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-no-changes-yet.png](after/01-no-changes-yet.png)
![02-changes-after-refresh.png](after/02-changes-after-refresh.png)
![03-labels.png](after/03-labels.png)
![04-impact-kpi-row.png](after/04-impact-kpi-row.png)
![04-impact.png](after/04-impact.png)
![05-collabiq-dm-counts.png](after/05-collabiq-dm-counts.png)
![05-collabiq-dm.png](after/05-collabiq-dm.png)
![05-history.png](after/05-history.png)
![06-history.png](after/06-history.png)
![06-reviewed-after-reload.png](after/06-reviewed-after-reload.png)
![06-reviewed.png](after/06-reviewed.png)
![07-reviewed-after-reload.png](after/07-reviewed-after-reload.png)
![07-reviewed.png](after/07-reviewed.png)
![07-what-if.png](after/07-what-if.png)
![08-what-if.png](after/08-what-if.png)
![08-widening-safe.png](after/08-widening-safe.png)
![09-owner-pulseiq.png](after/09-owner-pulseiq.png)
![09-refresh-failed.png](after/09-refresh-failed.png)
![10-table-dropped.png](after/10-table-dropped.png)
![11-Bea-no-table-page.png](after/11-Bea-no-table-page.png)
![11-bea-search-empty.png](after/11-bea-search-empty.png)
![12-Bea-pulseiq.png](after/12-Bea-pulseiq.png)
![13-Ana-search.png](after/13-Ana-search.png)
![14-Ana-impact.png](after/14-Ana-impact.png)
![15-Ana-what-if.png](after/15-Ana-what-if.png)
![16-Ana-pulseiq.png](after/16-Ana-pulseiq.png)
![17-widening-safe.png](after/17-widening-safe.png)
![18-refresh-failed.png](after/18-refresh-failed.png)
![19-table-dropped.png](after/19-table-dropped.png)
![failure.png](after/failure.png)
