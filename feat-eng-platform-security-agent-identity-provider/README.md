# Onboard AI agents with their own identity, team and responsibilities

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/21

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Access management → Integrations lists no AI agents
2. Agents: existing agents with team, responsible person, status and last sign-in
3. New agent, by keyboard. Create without a responsible person is blocked
4. Choose Tom Team lead and create the agent: the secret is shown once
5. 'I have copied it', then reload: the secret is gone for good
6. The agent signs in at /oauth/token; its Activity shows 'Signed in'
7. Access: what this agent can and cannot do, in plain words
8. Add a picture
9. A picture that is too large: the error appears by the buttons, with focus on it
10. New secret: it appears right under the button, on screen and focused. Both secrets work
11. Revoke the first secret: it is refused; Activity shows issue and revoke
12. Deactivate: status Inactive, sign-in and issued tokens are refused, history stays
13. CollabIQ: a deactivated agent is not offered
14. Activate the agent again
15. CollabIQ, new message: found as 'AI agent' with team, duties and who answers for it
16. Open a direct message with the agent
17. The agent replies in that chat with its own credentials
18. Agents: Work activity shows what the agent did, apart from its account activity
19. 'Open in Audit log' shows the same actions, filtered to this agent
20. Tom's account is deactivated: the agent 'Needs a responsible person'
21. Edit the agent and choose an active person
22. Edit: set the voice to none. It stays cleared after a reload
23. A team gives it more access: the agent's page says so. The people screen cannot add any
24. Least privilege: Integrations cannot create an '(AI agent)' account
25. Directory API: a factory syncs an agent twice, then updates its title
26. Clean up: deactivate the factory-test agents

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-platform-security-agent-identity-provider-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-platform-security-agent-identity-provider-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-integrations.png](after/01-integrations.png)
![02-agents.png](after/02-agents.png)
![03-responsible-required.png](after/03-responsible-required.png)
![04-secret-once.png](after/04-secret-once.png)
![05-listed.png](after/05-listed.png)
![06-signed-in.png](after/06-signed-in.png)
![07-access.png](after/07-access.png)
![08-picture.png](after/08-picture.png)
![09-row-error.png](after/09-row-error.png)
![10-second-secret.png](after/10-second-secret.png)
![11-revoked.png](after/11-revoked.png)
![12-inactive.png](after/12-inactive.png)
![13-chat-inactive.png](after/13-chat-inactive.png)
![14-active.png](after/14-active.png)
![15-chat-card.png](after/15-chat-card.png)
![16-direct-message.png](after/16-direct-message.png)
![17-agent-message.png](after/17-agent-message.png)
![18-work-activity.png](after/18-work-activity.png)
![19-audit-log.png](after/19-audit-log.png)
![20-needs-responsible.png](after/20-needs-responsible.png)
![21-responsible-chosen.png](after/21-responsible-chosen.png)
![22-voice-cleared.png](after/22-voice-cleared.png)
![23-extra-access.png](after/23-extra-access.png)
![24-integration-refused.png](after/24-integration-refused.png)
![25-synced.png](after/25-synced.png)
![26-cleanup.png](after/26-cleanup.png)
