# A vault for the credentials agents use

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/52

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Access management → Secrets
2. Store a secret: the value is typed once; only people can be picked as owner
3. A duplicate name is refused with a message
4. A second person with no grant: no secrets listed and no New secret button
5. Opening a secret page directly is refused too
6. Grant the AI agent access: a purpose and an end are both required
7. The agent reads it with its own token; the read is in the access log
8. Rotate: the grant shows the agent last read the older version
9. The agent's next read gets the new value: the grant shows current
10. Revoke the grant: the agent's next read is refused
11. The agent asks for access again; the owner approves it on the secret page
12. Over MCP the agent lists its secrets (no values) and asks for access
13. Revoke the secret: every read is refused, and the log shows both refusals
14. A grant that had not started, and one that has ended, were refused with their reason
15. The list flags grants ending soon, never used, and a deactivated agent
16. The second person, now granted: only their own grant, and no value
17. An owner who is not an administrator sees only their own secret
18. They grant access and revoke it again
19. They rotate it and read its access log
20. Clean up: the test secret is revoked

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-platform-security-agent-secrets-vault-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-platform-security-agent-secrets-vault-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-integrations.png](after/01-integrations.png)
![01-list.png](after/01-list.png)
![02-detail.png](after/02-detail.png)
![02-listed.png](after/02-listed.png)
![02-new-secret.png](after/02-new-secret.png)
![03-duplicate.png](after/03-duplicate.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![04-channel.png](after/04-channel.png)
![04-no-grant.png](after/04-no-grant.png)
![05-page-refused.png](after/05-page-refused.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![06-grant-needs-end.png](after/06-grant-needs-end.png)
![06-grant-needs-purpose.png](after/06-grant-needs-purpose.png)
![06-granted.png](after/06-granted.png)
![06-removed.png](after/06-removed.png)
![07-log.png](after/07-log.png)
![08-rotated-older.png](after/08-rotated-older.png)
![09-current.png](after/09-current.png)
![11-approved.png](after/11-approved.png)
![11-request.png](after/11-request.png)
![12-mcp-request.png](after/12-mcp-request.png)
![13-revoked-log.png](after/13-revoked-log.png)
![14-refusals.png](after/14-refusals.png)
![15-flags.png](after/15-flags.png)
![16-mine.png](after/16-mine.png)
![17-own-list.png](after/17-own-list.png)
![18-own-grant.png](after/18-own-grant.png)
![19-own-log.png](after/19-own-log.png)
![20-cleanup.png](after/20-cleanup.png)
![failure.png](after/failure.png)
