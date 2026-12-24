# DecisionIQ date filters: '!=', '>' and 'in' on a date-and-time column treat a plain day as midnight only

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/129

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open DecisionIQ
2. Run with no filter
3. No filter: 129 flights read
4. Scope flights: scheduled departure = 2026-12-15
5. Scenario run, = 2026-12-15: 129 flights read
6. Scope flights: scheduled departure != 2026-12-15
7. Scenario run, != 2026-12-15: 129 flights read
8. Scope flights: scheduled departure in 2026-12-15
9. Scenario run, in 2026-12-15: 0 flights read
10. Scope flights: scheduled departure not in 2026-12-15
11. Scenario run, not in 2026-12-15: 129 flights read
12. Scope flights: scheduled departure > 2026-12-15
13. Scenario run, > 2026-12-15: 129 flights read
14. FAILED: scheduled_departure != 2026-12-15: 129 flights, expected 0 (total 129) | scheduled_departure in 2026-12-15: 0 flights, expected 129 (total 129) | scheduled_departure not_in 2026-12-15: 129 flights, expected 0 (total 129) | scheduled_departure > 2026-12-15: 129 flights, expected 0 (total 129) | '= day' (129) + '!= day' (129) = 258, not the total 129
15. FAILED: scheduled_departure != 2026-12-15: 129 flights, expected 0 (total 129) | scheduled_departure in 2026-12-15: 0 flights, e

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ml-ds-decisioniq-row-filter-day-bounds-datetime-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ml-ds-decisioniq-row-filter-day-bounds-datetime-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![03-no-filter.png](before/03-no-filter.png)
![04-filter-x.png](before/04-filter-x.png)
![05-scenario-run-2026-12-15.png](before/05-scenario-run-2026-12-15.png)
![06-filter-xx.png](before/06-filter-xx.png)
![07-scenario-run-2026-12-15.png](before/07-scenario-run-2026-12-15.png)
![08-filter-in.png](before/08-filter-in.png)
![09-scenario-run-in-2026-12-15.png](before/09-scenario-run-in-2026-12-15.png)
![10-filter-notxin.png](before/10-filter-notxin.png)
![11-scenario-run-not-in-2026-12-15.png](before/11-scenario-run-not-in-2026-12-15.png)
![12-filter-x.png](before/12-filter-x.png)
![13-scenario-run-2026-12-15.png](before/13-scenario-run-2026-12-15.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open DecisionIQ
2. Run with no filter
3. No filter: 129 flights read
4. Scope flights: scheduled departure = 2026-12-15
5. Scenario run, = 2026-12-15: 129 flights read
6. Scope flights: scheduled departure != 2026-12-15
7. Scenario run, != 2026-12-15: 0 flights read
8. Scope flights: scheduled departure in 2026-12-15
9. Scenario run, in 2026-12-15: 129 flights read
10. Scope flights: scheduled departure not in 2026-12-15
11. Scenario run, not in 2026-12-15: 0 flights read
12. Scope flights: scheduled departure > 2026-12-15
13. Scenario run, > 2026-12-15: 0 flights read
14. Counts add up: = day + != day equals the total

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ml-ds-decisioniq-row-filter-day-bounds-datetime-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ml-ds-decisioniq-row-filter-day-bounds-datetime-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![03-no-filter-1.png](after/03-no-filter-1.png)
![04-filter-x.png](after/04-filter-x.png)
![05-scenario-run-2026-12-15-2.png](after/05-scenario-run-2026-12-15-2.png)
![06-filter-xx.png](after/06-filter-xx.png)
![07-scenario-run-2026-12-15-3.png](after/07-scenario-run-2026-12-15-3.png)
![08-filter-in.png](after/08-filter-in.png)
![09-scenario-run-in-2026-12-15-4.png](after/09-scenario-run-in-2026-12-15-4.png)
![10-filter-notxin.png](after/10-filter-notxin.png)
![11-scenario-run-not-in-2026-12-15-5.png](after/11-scenario-run-not-in-2026-12-15-5.png)
![12-filter-x.png](after/12-filter-x.png)
![13-scenario-run-2026-12-15-6.png](after/13-scenario-run-2026-12-15-6.png)
