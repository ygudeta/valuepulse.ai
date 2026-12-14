# Approvals inbox: people approve or reject what agents ask for

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/50

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Set up factory-test data: two agents, permissions, two files, a data access request
2. The agent gets a supervisor (Tom) on the Agents screen
3. The agent asks; the request shows in the inbox
4. The approver is told in chat and by email
5. Filters by agent, kind, risk and age narrow the list and combine
6. Ask a question; the agent replies
7. Approve with a comment; the waiting agent is told at once
8. The approval is used once, for the exact action; other attempts are refused
9. Reject needs a comment
10. The agent tries to approve its own request: refused, it stays pending
11. High risk: open the evidence, accept what cannot be opened, then approve
12. Delegate: Ana is offered, Bea (no approve permission) is not
13. As Bea (no approve permission): not listed, not found, cannot decide their own data request
14. As Ana, the delegate: sees the request and approves it
15. As Tom, the supervisor: sees the agent's requests, view only
16. A data access request is decided from the same inbox
17. A request past its deadline is not approved
18. The audit log shows the requests and decisions

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-platform-security-approvals-inbox-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-platform-security-approvals-inbox-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-integrations.png](after/01-integrations.png)
![02-detail.png](after/02-detail.png)
![02-supervisor-chosen.png](after/02-supervisor-chosen.png)
![02-supervisor-saved.png](after/02-supervisor-saved.png)
![03-count-before.png](after/03-count-before.png)
![03-count-plus-one.png](after/03-count-plus-one.png)
![03-inbox.png](after/03-inbox.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![04-channel.png](after/04-channel.png)
![04-chat-notice.png](after/04-chat-notice.png)
![04-notices-in-history.png](after/04-notices-in-history.png)
![05-filter-kind.png](after/05-filter-kind.png)
![05-filters-combined.png](after/05-filters-combined.png)
![05-filters-empty.png](after/05-filters-empty.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![06-question-and-reply.png](after/06-question-and-reply.png)
![06-removed.png](after/06-removed.png)
![07-approved.png](after/07-approved.png)
![08-used-once.png](after/08-used-once.png)
![09-comment-required.png](after/09-comment-required.png)
![09-rejected.png](after/09-rejected.png)
![10-agent-cannot-approve.png](after/10-agent-cannot-approve.png)
![11-evidence-checked.png](after/11-evidence-checked.png)
![11-evidence-private.png](after/11-evidence-private.png)
![11-high-risk-approved.png](after/11-high-risk-approved.png)
![12-delegate-choice.png](after/12-delegate-choice.png)
![12-delegated.png](after/12-delegated.png)
![13-outsider-inbox.png](after/13-outsider-inbox.png)
![13-outsider-not-found.png](after/13-outsider-not-found.png)
![14-delegate-approved.png](after/14-delegate-approved.png)
![14-delegate-inbox.png](after/14-delegate-inbox.png)
![15-supervisor-my-agents.png](after/15-supervisor-my-agents.png)
![15-supervisor-no-decide-buttons.png](after/15-supervisor-no-decide-buttons.png)
![16-data-access-approved.png](after/16-data-access-approved.png)
![16-data-access-in-inbox.png](after/16-data-access-in-inbox.png)
![17-expired.png](after/17-expired.png)
![18-audit-log-created.png](after/18-audit-log-created.png)
![18-audit-log.png](after/18-audit-log.png)
![failure.png](after/failure.png)
