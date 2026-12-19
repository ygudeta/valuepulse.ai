# Object explorer: search, filter, save and act on business objects

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/79

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Prepare factory-test setup: restricted fields and one action
2. Open the data product and its ontology
3. Open the Data tab and choose Explore objects
4. Pick Account and search by text
5. Add a filter on a number property
6. Filter on linked objects: accounts with more than 3 orders over 3000
7. Open a property panel, choose a bar by keyboard, show it as a table
8. Open an object page
9. Save the filtered set as a live filter and as a snapshot, then reopen it
10. Sharing with someone who cannot read this product is refused
11. Select 3 rows and request an action
12. The approvals screen lists exactly those 3 objects
13. The object page shows the pending request in its action history
14. A large object type pages on the server: Transaction (1,056,320 rows)
15. Large type paged (page change on 1M rows took 1762 ms including a 1.2 s wait)
16. Toxicology product: save two sets and share them with Bea, who can read it
17. A14 setup: factory-test work orders; the action's key is Order Code, the identity is Order ID
18. Bea opens the factory-test work orders in the object explorer
19. Bea selects 3 work orders and requests 'factory-test: mark reviewed'
20. The owner opens the approvals screen: 3 requests from Bea
21. The owner approves the 3 requests
22. Each of the 3 objects shows the approved run in its action history
23. The audit log shows each run's request by Bea and approval by the owner
24. Done

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-object-explorer-search-filter-save-and-act-on-bu-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-object-explorer-search-filter-save-and-act-on-bu-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![03-data-tab-with-explore.png](after/03-data-tab-with-explore.png)
![03-explorer-account.png](after/03-explorer-account.png)
![04-searched.png](after/04-searched.png)
![05-two-filters.png](after/05-two-filters.png)
![06-link-filter-applied.png](after/06-link-filter-applied.png)
![06-link-filter-dialog.png](after/06-link-filter-dialog.png)
![07-bar-filter-added.png](after/07-bar-filter-added.png)
![07-property-as-table.png](after/07-property-as-table.png)
![07-property-panel.png](after/07-property-panel.png)
![08-object-page.png](after/08-object-page.png)
![09-set-reopened.png](after/09-set-reopened.png)
![09-sets-saved.png](after/09-sets-saved.png)
![10-share-refused.png](after/10-share-refused.png)
![11-run-panel.png](after/11-run-panel.png)
![11-run-sent.png](after/11-run-sent.png)
![12-approval-screen.png](after/12-approval-screen.png)
![13-object-history.png](after/13-object-history.png)
![14-large-type.png](after/14-large-type.png)
![16-shared-with-bea.png](after/16-shared-with-bea.png)
![16-toxicology-explorer.png](after/16-toxicology-explorer.png)
![18-a14-bea-explorer.png](after/18-a14-bea-explorer.png)
![19-a14-bea-requested.png](after/19-a14-bea-requested.png)
![19-a14-bea-run-panel.png](after/19-a14-bea-run-panel.png)
![20-a14-approvals-pending.png](after/20-a14-approvals-pending.png)
![21-a14-approvals-applied.png](after/21-a14-approvals-applied.png)
![22-a14-object-1-history.png](after/22-a14-object-1-history.png)
![22-a14-object-2-history.png](after/22-a14-object-2-history.png)
![22-a14-object-3-history.png](after/22-a14-object-3-history.png)
![23-a14-audit-approval-detail.png](after/23-a14-audit-approval-detail.png)
![23-a14-audit-log.png](after/23-a14-audit-log.png)
![23-a14-audit-request-detail.png](after/23-a14-audit-request-detail.png)
