# Snowflake lineage: escape object names in the query and log failures properly instead of Console.WriteLine

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/122

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open Explorer
2. Open the table menu of CUSTOMERS
3. Open Lineage when Snowflake lineage could not be read (both directions failed)
4. FAILED: Bug shown: lineage could not be read, yet the view shows an empty graph with no warning (notices: 2, rewritten responses

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-data-platform-snowflake-lineage-escape-and-log-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-data-platform-snowflake-lineage-escape-and-log-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![03-lineage-failure-looks-empty.png](before/03-lineage-failure-looks-empty.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Explorer and the Lineage tab of Snowflake table CUSTOMERS (A7: lineage read fine)
2. A7: lineage graph is shown and there is no 'lineage unavailable' notice
3. A6: reopen Lineage after a scan where Snowflake lineage could not be read
4. A6: 'lineage unavailable' notice is shown instead of the plain empty state

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-data-platform-snowflake-lineage-escape-and-log-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-data-platform-snowflake-lineage-escape-and-log-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-explorer.png](after/01-explorer.png)
![01-lineage-healthy.png](after/01-lineage-healthy.png)
![02-menu.png](after/02-menu.png)
![02-table.png](after/02-table.png)
![03-lineage-unavailable-notice.png](after/03-lineage-unavailable-notice.png)
![03-lineage.png](after/03-lineage.png)
![failure.png](after/failure.png)
