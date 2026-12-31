# KPI card run writes the whole answer (warehouse rows included) to the server console on every run

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/138

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open the Formula 1 board
2. Open PulseIQ and ask for a KPI card on Formula 1
3. The answer card shows the value

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-kpi-query-stop-dumping-conversation-to-console-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-kpi-query-stop-dumping-conversation-to-console-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-board.png](before/01-board.png)
![02-question.png](before/02-question.png)
![03-answer.png](before/03-answer.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the Formula 1 board
2. Open PulseIQ and ask for a KPI card on Formula 1
3. The answer card shows the value
4. Run the KPI through the dashboard KPI path (ExecuteKpiQuery)

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-kpi-query-stop-dumping-conversation-to-console-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-kpi-query-stop-dumping-conversation-to-console-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-board.png](after/01-board.png)
![02-question.png](after/02-question.png)
![03-answer.png](after/03-answer.png)
![04-after-kpi-path.png](after/04-after-kpi-path.png)
![failure.png](after/failure.png)
