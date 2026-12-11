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

1. Open PulseBI and the Airline Operations Performance Overview dashboard
2. Edit the dashboard and modify the Delay Rate widget
3. Add Metrics, then New calculated field
4. Type AVG([delay_minutes]) and Check: the real column is accepted
5. Save the field and use it in the Delay Rate widget
6. Open the editor again: an unknown column [nope_col] is still rejected

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-bi-viz-calc-check-real-columns-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-bi-viz-calc-check-real-columns-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-dashboard.png](after/01-dashboard.png)
![01-pulsebi-list.png](after/01-pulsebi-list.png)
![02-widget-editor.png](after/02-widget-editor.png)
![03-add-metrics-menu.png](after/03-add-metrics-menu.png)
![03-calc-editor.png](after/03-calc-editor.png)
![04-check-result.png](after/04-check-result.png)
![05-field-saved.png](after/05-field-saved.png)
![05-widget-metric-replaced.png](after/05-widget-metric-replaced.png)
![05-widget-with-field.png](after/05-widget-with-field.png)
![06-unknown-rejected.png](after/06-unknown-rejected.png)
