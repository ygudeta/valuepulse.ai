# Negative money shows as "$-1.2M" instead of "-$1.2M" in alerts, KPI calculation preview, board parameters and DecisionIQ results

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/132

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open the Loan Portfolio Performance Dashboard
2. Open Alerts & subscriptions from the board menu
3. Open KPI alerts and start a new alert
4. Pick a currency KPI to watch
5. Type a negative threshold of -1200000
6. FAILED: Threshold reads with the sign after the symbol: Email when Average Granted Loan Amount is below $-1.2M, checked every 1 

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-frontend-negative-money-sign-before-currency-symbol-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-frontend-negative-money-sign-before-currency-symbol-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-board.png](before/01-board.png)
![04-kpi-picked.png](before/04-kpi-picked.png)
![05-negative-threshold.png](before/05-negative-threshold.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open a factory-test board whose parameter is a negative currency value (-500)
2. Open the Loan Portfolio Performance Dashboard
3. Open Alerts & subscriptions from the board menu
4. Open KPI alerts and start a new alert
5. Pick a currency KPI to watch
6. Type a negative threshold of -1200000
7. Open the board editor (Edit), nothing will be saved
8. Open a KPI card's menu and choose Modify
9. Add a metric and choose a new calculated field
10. Write a negative formula, format it as currency and check it

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-frontend-negative-money-sign-before-currency-symbol-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-frontend-negative-money-sign-before-currency-symbol-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-board-parameter.png](after/01-board-parameter.png)
![02-board.png](after/02-board.png)
![05-kpi-picked.png](after/05-kpi-picked.png)
![06-negative-threshold.png](after/06-negative-threshold.png)
![09-calc-editor.png](after/09-calc-editor.png)
![10-calc-check-value.png](after/10-calc-check-value.png)
