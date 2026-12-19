# Dashboards: targets, reference lines and conditional colour rules

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/100

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the Formula 1 board
2. Edit the board, then a chart widget
3. Target from another measure
4. Add a rule: below the target
5. Add a rule: between 1000 and 3000
6. Average and median lines
7. The board shows icon and text, not only colour
8. Say it in words
9. Edit a rule, then remove it
10. Change the chart type: the target stays, a rule that cannot apply is listed with a note
11. A donut draws no per-mark colour: each rule says 'not shown for this chart type'
12. Back to bar: the rules apply again, no note
13. Remove a rule: its colour, icon and label are gone
14. Table widget: a rule on a column, data bars and a colour scale
15. The same rule twice on the constructors chart (the export must not fail on it)
16. A percent measure: rule 'below 85' on Classified rate (stored 0..1)
17. Save the board
18. Dark mode
19. Narrow window: the rule legend and the status line stay apart
20. Story view
21. Export to PowerPoint and PDF
22. The exported files: rendered page by page

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-bi-viz-dashboards-targets-reference-lines-and-condition-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-bi-viz-dashboards-targets-reference-lines-and-condition-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-board.png](after/01-board.png)
![02-board-editor.png](after/02-board-editor.png)
![02-targets-and-rules-panel.png](after/02-targets-and-rules-panel.png)
![03-target-measure.png](after/03-target-measure.png)
![05-two-rules.png](after/05-two-rules.png)
![06-reference-lines.png](after/06-reference-lines.png)
![07-chart-with-rules.png](after/07-chart-with-rules.png)
![08-assistant-rule.png](after/08-assistant-rule.png)
![09-rule-edited.png](after/09-rule-edited.png)
![10-type-changed-line.png](after/10-type-changed-line.png)
![11-type-donut-rule-not-shown.png](after/11-type-donut-rule-not-shown.png)
![12-type-changed-back-to-bar.png](after/12-type-changed-back-to-bar.png)
![13-rule-removed.png](after/13-rule-removed.png)
![14-table-rule-panel.png](after/14-table-rule-panel.png)
![14-table-rule.png](after/14-table-rule.png)
![15-duplicate-rule.png](after/15-duplicate-rule.png)
![16-percent-rule-board.png](after/16-percent-rule-board.png)
![16-percent-rule-form.png](after/16-percent-rule-form.png)
![17-save-details.png](after/17-save-details.png)
![17-saved-board.png](after/17-saved-board.png)
![17-saved-table.png](after/17-saved-table.png)
![18-dark.png](after/18-dark.png)
![19-narrow.png](after/19-narrow.png)
![20-story-chart.png](after/20-story-chart.png)
![20-story-table.png](after/20-story-table.png)
![21-export-pdf.png](after/21-export-pdf.png)
![21-export-pptx.png](after/21-export-pptx.png)
![22-pdf-classified-rate.png](after/22-pdf-classified-rate.png)
![22-pdf-top-10-constructors.png](after/22-pdf-top-10-constructors.png)
![22-pdf-top-10-drivers.png](after/22-pdf-top-10-drivers.png)
![22-pptx-classified-rate.png](after/22-pptx-classified-rate.png)
![22-pptx-top-10-constructors.png](after/22-pptx-top-10-constructors.png)
![22-pptx-top-10-drivers.png](after/22-pptx-top-10-drivers.png)
![failure.png](after/failure.png)
