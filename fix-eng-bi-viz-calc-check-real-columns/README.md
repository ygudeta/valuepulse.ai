# Calculated-field check recognises the dataset's real columns

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/15

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open the dashboards page
2. Check AVG([dep_delay]) on board 30993888
3. FAILED: AVG([dep_delay]) on board 30993888: expected ok=true, got {"ok":false,"error":"[dep_delay] isn't a field of this dataset

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-bi-viz-calc-check-real-columns-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-bi-viz-calc-check-real-columns-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-boards.png](before/01-boards.png)
![02-check.png](before/02-check.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the dashboards page
2. Check AVG([dep_delay]) on board 30993888
3. Check AVG([delay_minutes]) on board 2881680
4. Check AVG([no_such_column]) on board 30993888
5. Ask the assistant for a formula on board 30993888
6. A1: check AVG([arr_delay]) equals the KPI widget SQL value
7. A1: check AVG([dep_delay]) equals a direct SQL AVG(dep_delay)
8. A10: every widget on board 30993888 still loads
9. Regression: dashboards list and board details still load

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-bi-viz-calc-check-real-columns-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-bi-viz-calc-check-real-columns-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-boards.png](after/01-boards.png)
![02-check.png](after/02-check.png)
![03-check.png](after/03-check.png)
![04-check.png](after/04-check.png)
![05-suggest.png](after/05-suggest.png)
![06-a1-compare.png](after/06-a1-compare.png)
![06-regression.png](after/06-regression.png)
![07-a1-dep-delay-sql.png](after/07-a1-dep-delay-sql.png)
![07-a10-widgets.png](after/07-a10-widgets.png)
![08-a10-widgets.png](after/08-a10-widgets.png)
![08-regression.png](after/08-regression.png)
![09-regression.png](after/09-regression.png)
![failure.png](after/failure.png)
