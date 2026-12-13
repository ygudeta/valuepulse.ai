# Follow-up 'and by month' drops the cancelled filter and returns all flights per month

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/35

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open PulseIQ
2. Pin the chat to the flights product
3. Ask how many flights were cancelled
4. Reload the page (new connection, same chat)
5. Follow up: "and by month"
6. Check the follow-up SQL keeps the cancelled filter
7. FAILED: BUG: the follow-up SQL dropped the cancelled filter

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-followup-keeps-filters-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-followup-keeps-filters-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-app-loads.png](before/01-app-loads.png)
![02-first-answer.png](before/02-first-answer.png)
![02-product-pinned.png](before/02-product-pinned.png)
![03-first-answer.png](before/03-first-answer.png)
![04-follow-up-answer.png](before/04-follow-up-answer.png)
![04-reloaded.png](before/04-reloaded.png)
![05-follow-up-answer.png](before/05-follow-up-answer.png)
![05-follow-up-sql.png](before/05-follow-up-sql.png)
![06-follow-up-sql.png](before/06-follow-up-sql.png)
![06-follow-up-table.png](before/06-follow-up-table.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open PulseIQ
2. Pin the chat to the flights product
3. Ask how many flights were cancelled
4. Reload the page (new connection, same chat)
5. Follow up: "and by month"
6. Check the follow-up SQL keeps the cancelled filter
7. Check the monthly rows add up to 41,016

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-followup-keeps-filters-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-followup-keeps-filters-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-app-loads.png](after/01-app-loads.png)
![01-integrations.png](after/01-integrations.png)
![02-detail.png](after/02-detail.png)
![02-first-answer.png](after/02-first-answer.png)
![02-mention-menu.png](after/02-mention-menu.png)
![02-product-pinned.png](after/02-product-pinned.png)
![03-first-answer.png](after/03-first-answer.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![04-channel.png](after/04-channel.png)
![04-follow-up-answer.png](after/04-follow-up-answer.png)
![04-reloaded.png](after/04-reloaded.png)
![05-follow-up-answer.png](after/05-follow-up-answer.png)
![05-follow-up-sql.png](after/05-follow-up-sql.png)
![05-follow-up-table.png](after/05-follow-up-table.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![06-follow-up-sql.png](after/06-follow-up-sql.png)
![06-removed.png](after/06-removed.png)
![07-follow-up-table.png](after/07-follow-up-table.png)
![failure.png](after/failure.png)
