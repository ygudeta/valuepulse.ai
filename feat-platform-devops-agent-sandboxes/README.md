# A sandboxed computer per agent task

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/46

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Admin adds a Local Docker host and tests it; the other providers are not configured
2. A template: the tag latest is refused; a pinned image with an allow list is saved
3. After a reload, the saved template shows every value
4. Two AI agents join Engineering, each with a responsible person
5. Without Use sandboxes on its role, an agent is refused
6. The admin gives the agent role Use sandboxes
7. The agent asks for a sandbox for its task, and asking again gives the same one
8. Its own branch with the repository checked out, and both app parts answering
9. The sandbox cannot reach another agent's sandbox or the ValuePulse API (the commands fail)
10. With the network policy None, a setup command that needs the network fails at setup
11. Running shows CPU and memory moving while the agent works
12. The agent records its browser going through the app; a second recording waits its turn
13. Released with unsaved work: the patch, saved files and recording stay
14. The admin stops a sandbox and says why
15. Limit of one at once: the next request is refused and says which limit
16. Two requests at the same moment with a limit of one: only one sandbox is made
17. Untouched sandboxes are stopped, a working one is not, and the time limit ends even a busy one
18. Everything the agent did is on the audit log
19. Refused calls are on the audit log too, with the reason
20. Not part of this change (follow-up ticket): sandbox databases and private repositories

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-platform-devops-agent-sandboxes-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-platform-devops-agent-sandboxes-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-host-rate-zero.png](after/01-host-rate-zero.png)
![01-hosts-not-configured.png](after/01-hosts-not-configured.png)
![01-hosts.png](after/01-hosts.png)
![01-quota-use-before.png](after/01-quota-use-before.png)
![02-template-latest-refused.png](after/02-template-latest-refused.png)
![02-templates-saved.png](after/02-templates-saved.png)
![03-template-reloaded-more.png](after/03-template-reloaded-more.png)
![03-template-reloaded.png](after/03-template-reloaded.png)
![04-agent-created.png](after/04-agent-created.png)
![06-grant-review.png](after/06-grant-review.png)
![06-grant.png](after/06-grant.png)
![06-granted.png](after/06-granted.png)
![07-running.png](after/07-running.png)
![07-starting.png](after/07-starting.png)
![08-commands.png](after/08-commands.png)
![09-isolation.png](after/09-isolation.png)
![09-offline-setup-failed.png](after/09-offline-setup-failed.png)
![10-offline-setup-failed.png](after/10-offline-setup-failed.png)
![10-running-busy.png](after/10-running-busy.png)
![11-recording-plays.png](after/11-recording-plays.png)
![11-recording-waiting.png](after/11-recording-waiting.png)
![11-running-busy.png](after/11-running-busy.png)
![11-running-idle.png](after/11-running-idle.png)
![11-second-recording.png](after/11-second-recording.png)
![12-recording-plays.png](after/12-recording-plays.png)
![12-recording-waiting.png](after/12-recording-waiting.png)
![12-released.png](after/12-released.png)
![12-second-recording.png](after/12-second-recording.png)
![13-released.png](after/13-released.png)
![13-stop-reason.png](after/13-stop-reason.png)
![13-stopped-history.png](after/13-stopped-history.png)
![14-quota-refused.png](after/14-quota-refused.png)
![14-quota-use.png](after/14-quota-use.png)
![14-stop-reason.png](after/14-stop-reason.png)
![14-stopped-history.png](after/14-stopped-history.png)
![15-countdown.png](after/15-countdown.png)
![15-history.png](after/15-history.png)
![15-quota-refused.png](after/15-quota-refused.png)
![15-quota-use.png](after/15-quota-use.png)
![16-audit-masked.png](after/16-audit-masked.png)
![16-audit-recording.png](after/16-audit-recording.png)
![16-audit-release.png](after/16-audit-release.png)
![16-audit-request.png](after/16-audit-request.png)
![16-audit.png](after/16-audit.png)
![16-race-one-running.png](after/16-race-one-running.png)
![16-race-refused.png](after/16-race-refused.png)
![17-countdown.png](after/17-countdown.png)
![17-history.png](after/17-history.png)
![17-quota-use-after.png](after/17-quota-use-after.png)
![17-untested-databases.png](after/17-untested-databases.png)
![18-audit-masked.png](after/18-audit-masked.png)
![18-audit-recording.png](after/18-audit-recording.png)
![18-audit-release.png](after/18-audit-release.png)
![18-audit-request.png](after/18-audit-request.png)
![18-audit.png](after/18-audit.png)
![18-untested-repository-access.png](after/18-untested-repository-access.png)
![19-audit-refused-other-agent.png](after/19-audit-refused-other-agent.png)
![19-audit-refused-request.png](after/19-audit-refused-request.png)
![20-follow-up.png](after/20-follow-up.png)
![20-untested-databases.png](after/20-untested-databases.png)
![21-untested-repository-access.png](after/21-untested-repository-access.png)
![failure.png](after/failure.png)
