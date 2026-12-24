# DecisionIQ scenario filters: a backslash in a text value breaks out of the SQL string on MySQL-style sources

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/128

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open the Retail Workforce (MySQL) product and start a new scenario
2. Scope the Employees rows: Role Code equals a value
3. Run with the filter value ending in a backslash
4. Run with the filter value with a quote after a backslash
5. Run with the filter value with a single quote
6. Run with the filter value ordinary
7. Clean up: delete the test scenario
8. FAILED: failed: CASHIER\ -> SQL error: Run stopped Reading retail_workforce.employee from Retail Workforce · MySQL (DecisionIQ s

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ml-ds-decisioniq-row-filter-backslash-escape-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ml-ds-decisioniq-row-filter-backslash-escape-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-new-scenario.png](before/01-new-scenario.png)
![02-filter-added.png](before/02-filter-added.png)
![03-run-1.png](before/03-run-1.png)
![04-run-2.png](before/04-run-2.png)
![05-run-3.png](before/05-run-3.png)
![06-run-4.png](before/06-run-4.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the Retail Workforce (MySQL) product and start a new scenario
2. Scope the Employees rows: Role Code equals a value
3. Run with the filter value ending in a backslash
4. Run with the filter value with a quote after a backslash
5. Run with the filter value with a single quote
6. Run with the filter value ordinary
7. Clean up: delete the test scenario

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ml-ds-decisioniq-row-filter-backslash-escape-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ml-ds-decisioniq-row-filter-backslash-escape-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-new-scenario.png](after/01-new-scenario.png)
![02-filter-added.png](after/02-filter-added.png)
![03-run-1.png](after/03-run-1.png)
![04-run-2.png](after/04-run-2.png)
![05-run-3.png](after/05-run-3.png)
![06-run-4.png](after/06-run-4.png)
