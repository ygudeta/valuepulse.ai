# System health page: which connections, engines, jobs and agents are failing and why

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/111

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Add a factory-test connection to a closed local port
2. Open Admin, System health
3. Every row shows a state as text, last checked, a cause and a fix
4. The closed-port connection shows Failing, with a plain cause and a suggested fix
5. A feature that is not set up reads Not set up, with a Set it up link, and is not counted as failing
6. Recent failed jobs and agent events link to the connection behind them
7. Fix the cause: point the connection at a port that is listening, then Check now
8. Clean up the factory-test connection

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-frontend-system-health-page-which-connections-engines-job-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-frontend-system-health-page-which-connections-engines-job-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-system-health-rows.png](after/02-system-health-rows.png)
![03-closed-port-failing.png](after/03-closed-port-failing.png)
![03-rows-state-text.png](after/03-rows-state-text.png)
![04-closed-port-failing.png](after/04-closed-port-failing.png)
![04-not-set-up.png](after/04-not-set-up.png)
![05-not-set-up.png](after/05-not-set-up.png)
![05-recent-failures.png](after/05-recent-failures.png)
![06-check-now-healthy.png](after/06-check-now-healthy.png)
![06-check-now.png](after/06-check-now.png)
![06-recent-failures.png](after/06-recent-failures.png)
![07-check-now-healthy.png](after/07-check-now-healthy.png)
![failure.png](after/failure.png)
