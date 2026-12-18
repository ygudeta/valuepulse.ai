# Notification centre: approvals, mentions, assignments, agent results and failures in one place

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/71

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the home page as the owner
2. The bell shows no number when nothing is unread
3. Ana Analyst mentions the owner in chat and assigns the owner a work item
4. Both arrive live: the bell goes to 2 without a reload
5. The panel lists a Mention and an Assigned item, each naming Ana Analyst, newest first
6. Open the Mention: it goes to the chat and the count falls by one
7. Mark it unread again, then see the same count on the full page
8. Filter the page by Mentions, and with 'Unread only'
9. Many more mentions: the page pages through more than 20
10. Mark all read: the count is 0 and the number leaves the bell
11. Choose types: switch Mentions off
12. The choice is kept after a reload
13. At 360 px the panel is a full-width sheet and Escape returns to the bell
14. With the live connection blocked, the bell catches up by polling (within 60 seconds)
15. The owner sets up a factory-test agent
16. The agent asks the owner for approval (factory-test)
17. The Approval row in the panel links to the request, with no approve or reject control in the panel
18. Open the approval: it goes to the request, which is still waiting for a decision
19. The owner asks the agent two things in chat; the agent finishes the first and fails the second
20. The owner's panel, filtered to Agents, shows 'Agent finished' and 'Agent failed' rows naming the agent, with a short reason
21. The owner adds a connection that cannot be reached (factory-test); its first job fails
22. The panel, filtered to Failed jobs, shows the 'Failed job or check' row (the scan runs every minute)
23. Open it: it goes to the job or connection that failed

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-frontend-notification-centre-approvals-mentions-assignmen-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-frontend-notification-centre-approvals-mentions-assignmen-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-bell-zero.png](after/02-bell-zero.png)
![04-bell-two.png](after/04-bell-two.png)
![05-panel-two-items.png](after/05-panel-two-items.png)
![06-opened-mention.png](after/06-opened-mention.png)
![07-page-same-count.png](after/07-page-same-count.png)
![08-opened-mention.png](after/08-opened-mention.png)
![08-page-mentions-unread.png](after/08-page-mentions-unread.png)
![09-page-same-count.png](after/09-page-same-count.png)
![09-page-two.png](after/09-page-two.png)
![10-all-read.png](after/10-all-read.png)
![10-page-mentions-unread.png](after/10-page-mentions-unread.png)
![11-page-two.png](after/11-page-two.png)
![11-types-mentions-off.png](after/11-types-mentions-off.png)
![12-all-read.png](after/12-all-read.png)
![12-types-kept-off.png](after/12-types-kept-off.png)
![13-page-360.png](after/13-page-360.png)
![13-panel-360.png](after/13-panel-360.png)
![13-types-mentions-off.png](after/13-types-mentions-off.png)
![14-polled.png](after/14-polled.png)
![14-types-kept-off.png](after/14-types-kept-off.png)
![15-page-360.png](after/15-page-360.png)
![15-panel-360.png](after/15-panel-360.png)
![16-polled.png](after/16-polled.png)
![17-approval-row.png](after/17-approval-row.png)
![18-approval-opened-pending.png](after/18-approval-opened-pending.png)
![20-agent-rows.png](after/20-agent-rows.png)
![22-failed-job-row.png](after/22-failed-job-row.png)
![23-failed-job-opened.png](after/23-failed-job-opened.png)
![failure.png](after/failure.png)
