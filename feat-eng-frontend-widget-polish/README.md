# Consistent KPI cards and chart styling in answers and dashboards

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/70

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Set up the factory-test data: synthetic daily sales dated up to today (for the last-30-days comparison)
2. Ask PulseIQ for a chart
3. Add the chart to a new dashboard (factory-test)
4. A3: the pinned chart keeps the palette, axis label size and grid line (light)
5. Ask PulseIQ for one number as a KPI card, with a long label
6. No change line on this card: the Formula 1 sample has no last-30-days window, so no good/bad change is shown (A7 is shown below on dated data)
7. Add the KPI card to the same dashboard
8. Answer card (light): contrast label 7.9:1, value 18.3:1
9. A8: a screen reader hears on the answer card: "Total Flights Operated 976, A total of 976 flights were operated across all routes and aircraft types."
10. A1 A2 (light): dashboard card shows 976, answer showed 976; same card styles
11. A8: a screen reader hears on the dashboard card: "Total Flights Operated 976"
12. Answer card (dark): contrast label 9:1, value 15.7:1
13. A8: a screen reader hears on the answer card: "Total Flights Operated 976, A total of 976 flights were operated across all routes and aircraft types."
14. A1 A2 (dark): dashboard card shows 976, answer showed 976; same card styles
15. A8: a screen reader hears on the dashboard card: "Total Flights Operated 976"
16. A3 A4: the answer chart in dark mode
17. A3 A4: the dashboard chart in dark mode, same palette, axis labels and grid
18. A9: edit the dashboard and open the KPI widget
19. A9: give it a long name, the full number format (1,234) and its own colour
20. A9: after saving and reloading it shows 976.00 in the chosen colour
21. A5 phone (light): dashboard card, long label on 2 lines, value whole, no sideways scroll
22. A5 phone (light): answer card, label on 1 line(s), value whole, no sideways scroll
23. A5 phone (dark): dashboard card, long label on 2 lines, value whole, no sideways scroll
24. A5 phone (dark): answer card, label on 1 line(s), value whole, no sideways scroll
25. A7: ask PulseIQ for total revenue on factory-test Recent Sales (synthetic data dated up to today)
26. A7: add the revenue card to a new dashboard (factory-test)
27. A7 (light): the answer card shows "▲ 14.1% vs previous 30 days" (good)
28. A7 (light): the dashboard copy shows the same "▲ 14.1% vs previous 30 days" in the same good colour
29. A8: a screen reader hears: "Total Recent Sales Revenue $1.5M, up 14.1% vs previous 30 days"
30. A7 (dark): the answer card shows "▲ 14.1% vs previous 30 days" (good)
31. A7 (dark): the dashboard copy shows the same "▲ 14.1% vs previous 30 days" in the same good colour
32. A8: a screen reader hears: "Total Recent Sales Revenue $1.5M, up 14.1% vs previous 30 days"
33. A6 loading: reload the dashboard while the data is slowed down on purpose
34. A6 empty on the dashboard: UNTESTED, this board has no date filter to produce an empty result
35. A6 error: the data requests are blocked on purpose, then the dashboard is reloaded
36. A6: Try again brings the values back
37. A6 Try again on a failed answer: UNTESTED, a failed answer cannot be forced from the browser
38. A6 empty on an answer: ask for a period with no flights
39. A6 empty: the answer says no data for this period

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-frontend-widget-polish-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-frontend-widget-polish-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-answer-loading.png](after/01-answer-loading.png)
![01-bi-boards.png](after/01-bi-boards.png)
![01-chat-chart-light.png](after/01-chat-chart-light.png)
![02-answer-loading.png](after/02-answer-loading.png)
![02-board-kpi-light.png](after/02-board-kpi-light.png)
![02-chat-chart-light.png](after/02-chat-chart-light.png)
![02-pin-chart-dialog.png](after/02-pin-chart-dialog.png)
![03-board-chart-light.png](after/03-board-chart-light.png)
![03-pin-chart-dialog.png](after/03-pin-chart-dialog.png)
![04-answer-light.png](after/04-answer-light.png)
![04-answer-loading.png](after/04-answer-loading.png)
![04-board-chart-light.png](after/04-board-chart-light.png)
![05-answer-light.png](after/05-answer-light.png)
![05-answer-loading.png](after/05-answer-loading.png)
![05-pin-kpi-dialog.png](after/05-pin-kpi-dialog.png)
![06-answer-card-light.png](after/06-answer-card-light.png)
![06-pin-kpi-dialog.png](after/06-pin-kpi-dialog.png)
![07-answer-card-light.png](after/07-answer-card-light.png)
![07-pin-kpi-dialog.png](after/07-pin-kpi-dialog.png)
![08-answer-card-light.png](after/08-answer-card-light.png)
![08-pinned-card-light.png](after/08-pinned-card-light.png)
![09-pinned-card-light.png](after/09-pinned-card-light.png)
![10-answer-card-dark.png](after/10-answer-card-dark.png)
![10-pinned-card-light.png](after/10-pinned-card-light.png)
![11-answer-card-dark.png](after/11-answer-card-dark.png)
![12-answer-card-dark.png](after/12-answer-card-dark.png)
![12-pinned-card-dark.png](after/12-pinned-card-dark.png)
![13-pinned-card-dark.png](after/13-pinned-card-dark.png)
![14-chat-chart-dark.png](after/14-chat-chart-dark.png)
![14-pinned-card-dark.png](after/14-pinned-card-dark.png)
![15-board-chart-dark.png](after/15-board-chart-dark.png)
![15-chat-chart-dark.png](after/15-chat-chart-dark.png)
![16-board-chart-dark.png](after/16-board-chart-dark.png)
![16-chat-chart-dark.png](after/16-chat-chart-dark.png)
![17-board-chart-dark.png](after/17-board-chart-dark.png)
![17-edit-applied.png](after/17-edit-applied.png)
![17-edit-overrides.png](after/17-edit-overrides.png)
![17-edit-saved.png](after/17-edit-saved.png)
![18-edit-applied.png](after/18-edit-applied.png)
![18-edit-overrides.png](after/18-edit-overrides.png)
![18-edit-saved.png](after/18-edit-saved.png)
![18-overrides-kept.png](after/18-overrides-kept.png)
![19-edit-applied.png](after/19-edit-applied.png)
![19-edit-overrides.png](after/19-edit-overrides.png)
![19-edit-saved.png](after/19-edit-saved.png)
![19-overrides-kept.png](after/19-overrides-kept.png)
![19-phone-pinned-light.png](after/19-phone-pinned-light.png)
![20-overrides-kept.png](after/20-overrides-kept.png)
![20-phone-answer-light.png](after/20-phone-answer-light.png)
![20-phone-pinned-light.png](after/20-phone-pinned-light.png)
![21-phone-answer-light.png](after/21-phone-answer-light.png)
![21-phone-pinned-dark.png](after/21-phone-pinned-dark.png)
![21-phone-pinned-light.png](after/21-phone-pinned-light.png)
![22-phone-answer-dark.png](after/22-phone-answer-dark.png)
![22-phone-answer-light.png](after/22-phone-answer-light.png)
![22-phone-pinned-dark.png](after/22-phone-pinned-dark.png)
![23-airline-changes-light.png](after/23-airline-changes-light.png)
![23-phone-answer-dark.png](after/23-phone-answer-dark.png)
![23-phone-pinned-dark.png](after/23-phone-pinned-dark.png)
![24-airline-changes-light.png](after/24-airline-changes-light.png)
![24-phone-answer-dark.png](after/24-phone-answer-dark.png)
![25-airline-changes-dark.png](after/25-airline-changes-dark.png)
![26-airline-changes-dark.png](after/26-airline-changes-dark.png)
![26-pin-compare-dialog.png](after/26-pin-compare-dialog.png)
![27-a7-answer-light.png](after/27-a7-answer-light.png)
![28-a7-board-light.png](after/28-a7-board-light.png)
![28-board-loading.png](after/28-board-loading.png)
![28-season-menu.png](after/28-season-menu.png)
![29-board-empty.png](after/29-board-empty.png)
![30-a7-answer-dark.png](after/30-a7-answer-dark.png)
![30-board-error.png](after/30-board-error.png)
![30-season-menu.png](after/30-season-menu.png)
![31-a7-board-dark.png](after/31-a7-board-dark.png)
![31-board-retried.png](after/31-board-retried.png)
![33-answer-loading.png](after/33-answer-loading.png)
![33-board-loading.png](after/33-board-loading.png)
![33-season-menu.png](after/33-season-menu.png)
![34-answer-empty.png](after/34-answer-empty.png)
![34-board-empty.png](after/34-board-empty.png)
![35-board-error.png](after/35-board-error.png)
![35-season-menu.png](after/35-season-menu.png)
![36-board-retried.png](after/36-board-retried.png)
![38-answer-loading.png](after/38-answer-loading.png)
![39-answer-empty.png](after/39-answer-empty.png)
![failure.png](after/failure.png)
