# Freshness and volume monitors with incidents and warnings on dashboards

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/105

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the table and its Monitor tab
2. Set freshness: older than 2 minutes, from the loaded_at column
3. Set row volume: between 100 and 200 rows, checked every 5 minutes
4. Enable: the first check finds the table stale and too big
5. Three more breaching checks fold into the same two incidents
6. Ask PulseIQ about the stale table: the answer card shows the badge and a caveat
7. Pin the KPI to a new board: the board and its KPI tile show the same badge
8. The owner got one notice per incident in the bell
9. The incidents are in the quality inbox
10. Snooze the freshness incident for 4 hours
11. Insert fresh rows and widen the row limit: the next check closes both incidents
12. The history chart shows data age and row count against their limits, across the breach and recovery
13. The inbox now shows the incidents as closed on recovery

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-bi-viz-freshness-and-volume-monitors-with-incidents-and-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-bi-viz-freshness-and-volume-monitors-with-incidents-and-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-monitor-tab.png](after/01-monitor-tab.png)
![03-settings.png](after/03-settings.png)
![04-two-incidents.png](after/04-two-incidents.png)
![05-folded.png](after/05-folded.png)
![06-answer-card-badge.png](after/06-answer-card-badge.png)
![07-board-and-kpi-badge.png](after/07-board-and-kpi-badge.png)
![08-bell.png](after/08-bell.png)
![09-inbox.png](after/09-inbox.png)
![10-snoozed.png](after/10-snoozed.png)
![11-closed-on-recovery.png](after/11-closed-on-recovery.png)
![12-history.png](after/12-history.png)
![13-inbox-closed.png](after/13-inbox-closed.png)
