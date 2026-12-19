# Answer tables: encode warehouse cell values and column names before they reach the browser

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/106

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Set up factory-test data with a markup row
2. Open PulseIQ and pick the factory-test product
3. Ask for the odd row, with a markup column alias
4. Check the table: did the warehouse markup render as HTML and run?
5. Reload the stored thread: the payload runs again for anyone who opens it
6. FAILED: Stored XSS (S3): window.__xss=1 set by <img onerror> from a warehouse cell; 1 <img src=x> element(s) rendered in table c

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-answer-table-cell-encoding-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-answer-table-cell-encoding-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-pulseiq-home.png](before/02-pulseiq-home.png)
![03-answer-table.png](before/03-answer-table.png)
![04-xss-fired.png](before/04-xss-fired.png)
![05-xss-fired-on-reopen.png](before/05-xss-fired-on-reopen.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Set up factory-test data with a markup row
2. Open PulseIQ and pick the factory-test product
3. Ask for the odd row, with a markup column alias
4. A1-A4: the cell and the header are literal text; nothing ran
5. A5: the measure value opens the traceable-number popover
6. A6: the KPI card shows the value, nothing ran
7. A8: download the answer as csv; the literal text is in the file
8. A7: the slides built from the same data show literal text
9. A5: a date cell and a measure in a fresh table keep their formatting
10. A12: WorkIQ - ask PulseIQ about the same product, the answer table shows the odd row

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-answer-table-cell-encoding-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-answer-table-cell-encoding-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![03-answer-table.png](after/03-answer-table.png)
![03-prompt-typed.png](after/03-prompt-typed.png)
![04-literal-text.png](after/04-literal-text.png)
![05-traceable-popover.png](after/05-traceable-popover.png)
![06-kpi-card.png](after/06-kpi-card.png)
![07-csv-downloaded.png](after/07-csv-downloaded.png)
![08-slides.png](after/08-slides.png)
![09-date-cells.png](after/09-date-cells.png)
![10-workiq-answer.png](after/10-workiq-answer.png)
![10-workiq-literal-text.png](after/10-workiq-literal-text.png)
![failure.png](after/failure.png)
