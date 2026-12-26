# MySQL and Databricks query-log failures go to Console.Error instead of the app logger

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/131

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open Explorer from the top bar
2. Run the query and see rows in the results grid

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-oncall-repo-query-log-failures-use-logger-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-oncall-repo-query-log-failures-use-logger-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-explorer-list.png](before/01-explorer-list.png)
![01-explorer-open.png](before/01-explorer-open.png)
![01-repository-list.png](before/01-repository-list.png)
![02-table-rows.png](before/02-table-rows.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Explorer from the top bar
2. Open a table on the MySQL connection (superhero) and see its rows

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-oncall-repo-query-log-failures-use-logger-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-oncall-repo-query-log-failures-use-logger-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-explorer-open.png](after/01-explorer-open.png)
![02-pick-mysql-connection.png](after/02-pick-mysql-connection.png)
![02-table-rows.png](after/02-table-rows.png)
