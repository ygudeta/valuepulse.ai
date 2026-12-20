# Agent schedule worker runs its retention purge queries every 10 seconds instead of once an hour

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/119

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open Access management, Agents
2. Hire a factory-test agent from the catalog
3. Open the agent and turn on its schedule, every minute
4. Wait for the next minute boundary and watch the timeline for the Scheduled run
5. Retire the factory-test agent

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-performance-agent-tick-purge-throttle-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-performance-agent-tick-purge-throttle-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-agents-list.png](before/01-agents-list.png)
![02-hire-review.png](before/02-hire-review.png)
![03-schedule-saved.png](before/03-schedule-saved.png)
![04-scheduled-run-appeared.png](before/04-scheduled-run-appeared.png)
![04-scheduled-run-detail.png](before/04-scheduled-run-detail.png)
![05-agent-retired.png](before/05-agent-retired.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Access management, Agents
2. Hire a factory-test agent from the catalog
3. Open the agent and turn on its schedule, every minute
4. Wait for the next minute boundary and watch the timeline for the Scheduled run
5. Retire the factory-test agent

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-performance-agent-tick-purge-throttle-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-performance-agent-tick-purge-throttle-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-agents-list.png](after/01-agents-list.png)
![02-hire-review.png](after/02-hire-review.png)
![03-schedule-saved.png](after/03-schedule-saved.png)
![04-scheduled-run-appeared.png](after/04-scheduled-run-appeared.png)
![04-scheduled-run-detail.png](after/04-scheduled-run-detail.png)
![05-agent-retired.png](after/05-agent-retired.png)
![failure.png](after/failure.png)
