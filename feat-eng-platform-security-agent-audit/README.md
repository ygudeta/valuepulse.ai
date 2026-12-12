# Every action an AI agent takes is audited

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/17

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. The admin creates an AI agent with an agent role
2. The agent signs in with its own credentials and works: two messages, a document, a query, one refused change
3. Audit log: one click on Agents
4. Pick the agent: what it did, on what, the result and when
5. The address keeps both filters: reload
6. A mistyped actor in the address is ignored; the API refuses it
7. Refused attempts can be filtered
8. Export CSV follows the agent filter
9. The agent's profile has its activity timeline
10. Open in Audit log lands on the log filtered to this agent
11. The agent saves two queries and deletes both at once: the log names each one
12. Clean up: the agent removes its test data, the admin removes the agent

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-platform-security-agent-audit-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-platform-security-agent-audit-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-agent-created.png](after/01-agent-created.png)
![01-integrations.png](after/01-integrations.png)
![02-detail.png](after/02-detail.png)
![03-agents-only.png](after/03-agents-only.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![04-agent-rows.png](after/04-agent-rows.png)
![04-channel.png](after/04-channel.png)
![04-query-detail.png](after/04-query-detail.png)
![05-after-reload.png](after/05-after-reload.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![06-denied.png](after/06-denied.png)
![06-mistyped-address.png](after/06-mistyped-address.png)
![06-removed.png](after/06-removed.png)
![07-denied.png](after/07-denied.png)
![08-activity.png](after/08-activity.png)
![09-activity.png](after/09-activity.png)
![09-from-profile.png](after/09-from-profile.png)
![10-cleaned-up.png](after/10-cleaned-up.png)
![10-from-profile.png](after/10-from-profile.png)
![10-named-deletes.png](after/10-named-deletes.png)
![11-cleaned-up.png](after/11-cleaned-up.png)
![11-named-deletes.png](after/11-named-deletes.png)
![12-cleaned-up.png](after/12-cleaned-up.png)
![failure.png](after/failure.png)
