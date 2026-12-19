# Agent budgets and an AI usage page for admins

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/85

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Set up a factory-test agent and seed AI usage rows
2. Open Admin, AI usage: the last 30 days
3. Every chart has a Table view with the same numbers
4. Change the period: a custom range finds the older row
5. Download the CSV of this breakdown
6. Open the agent's queue and run it by hand
7. Pause the agent: new events wait and the status says so
8. Resume the agent: the events are handed out again
9. Set a daily and a monthly limit in the Budget panel
10. At 80% the owner gets one notice
11. At 100% the agent's new events wait with 'Budget reached'
12. Ask for more budget: a Spend request goes to the approvals inbox

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-ai-agents-agent-budgets-and-an-ai-usage-page-for-admins-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-ai-agents-agent-budgets-and-an-ai-usage-page-for-admins-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-usage-30-days.png](after/02-usage-30-days.png)
![03-usage-table-view.png](after/03-usage-table-view.png)
![04-usage-custom-range.png](after/04-usage-custom-range.png)
![05-usage-csv-downloaded.png](after/05-usage-csv-downloaded.png)
![06-queue-queued.png](after/06-queue-queued.png)
![07-queue-paused.png](after/07-queue-paused.png)
![08-queue-resumed.png](after/08-queue-resumed.png)
![09-budget-bad-value.png](after/09-budget-bad-value.png)
![09-budget-saved-ok.png](after/09-budget-saved-ok.png)
![10-budget-warning.png](after/10-budget-warning.png)
![10-notification-80.png](after/10-notification-80.png)
![11-budget-reached.png](after/11-budget-reached.png)
![11-queue-budget-reached.png](after/11-queue-budget-reached.png)
![12-budget-ask-form.png](after/12-budget-ask-form.png)
![12-budget-request-sent.png](after/12-budget-request-sent.png)
![failure.png](after/failure.png)
