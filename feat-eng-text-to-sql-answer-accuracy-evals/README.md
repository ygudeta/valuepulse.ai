# Answer accuracy checks for PulseIQ, with history

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/39

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open PulseIQ and pick the superhero product with @
2. As the owner, open the product's Evals tab
3. SQL ground truth that is not a read-only SELECT is refused
4. Add a question expecting exactly 750 (tolerance 0)
5. Add SQL ground truth, written to change its answer after the first run
6. Add a question with a deliberately wrong value: 1000 within 10%
7. Run now: each question shows running, then pass, fail or error
8. Each result: expected beside actual, the generated SQL, and why it failed
9. Run again after the SQL ground truth has changed
10. Pass rate over time, the same numbers in a table, and what changed
11. Set the schedule to daily
12. Test setup: the next run is moved from tomorrow to now; waiting for the background scheduler (up to 5 minutes)
13. The scheduler ran it as the user who set it: history shows a run marked Scheduled
14. Test setup for lost access: the schedule's owner is now a user who cannot update this product; next run moved to now
15. No run started, and the page says why the schedule is paused
16. Turn the schedule off
17. Keyboard only: Tab to the buttons, Enter to open the form and a result
18. Accessibility scan of the Evals panel (WCAG A and AA)
19. At 375px wide, the Evals panel still fits
20. Cleanup: delete the factory-test questions

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-text-to-sql-answer-accuracy-evals-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-text-to-sql-answer-accuracy-evals-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-home.png](after/01-home.png)
![01-integrations.png](after/01-integrations.png)
![01-product.png](after/01-product.png)
![02-detail.png](after/02-detail.png)
![02-evals-tab.png](after/02-evals-tab.png)
![02-team-dialog.png](after/02-team-dialog.png)
![03-delete-refused.png](after/03-delete-refused.png)
![03-evals-empty.png](after/03-evals-empty.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![04-channel.png](after/04-channel.png)
![04-question-1-form.png](after/04-question-1-form.png)
![04-value-question.png](after/04-value-question.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![05-question-2-form.png](after/05-question-2-form.png)
![05-sql-question.png](after/05-sql-question.png)
![06-question-3-form.png](after/06-question-3-form.png)
![06-refused.png](after/06-refused.png)
![06-removed.png](after/06-removed.png)
![06-three-questions.png](after/06-three-questions.png)
![07-first-results.png](after/07-first-results.png)
![07-run-1-running.png](after/07-run-1-running.png)
![07-three-questions.png](after/07-three-questions.png)
![08-detail-1.png](after/08-detail-1.png)
![08-detail-2.png](after/08-detail-2.png)
![08-detail-3.png](after/08-detail-3.png)
![08-first-run.png](after/08-first-run.png)
![09-details-1.png](after/09-details-1.png)
![09-details-2.png](after/09-details-2.png)
![09-details-3.png](after/09-details-3.png)
![09-run-2-running.png](after/09-run-2-running.png)
![10-changes.png](after/10-changes.png)
![10-history.png](after/10-history.png)
![11-history.png](after/11-history.png)
![11-keyboard-form.png](after/11-keyboard-form.png)
![11-keyboard-result.png](after/11-keyboard-result.png)
![11-schedule-daily.png](after/11-schedule-daily.png)
![12-schedule.png](after/12-schedule.png)
![13-narrow-history.png](after/13-narrow-history.png)
![13-narrow-questions.png](after/13-narrow-questions.png)
![13-scheduled-run-in-history.png](after/13-scheduled-run-in-history.png)
![14-cleaned-up.png](after/14-cleaned-up.png)
![15-schedule-paused.png](after/15-schedule-paused.png)
![16-schedule-off.png](after/16-schedule-off.png)
![17-keyboard-form.png](after/17-keyboard-form.png)
![17-keyboard-result.png](after/17-keyboard-result.png)
![19-narrow-history.png](after/19-narrow-history.png)
![19-narrow-questions.png](after/19-narrow-questions.png)
![20-cleaned-up.png](after/20-cleaned-up.png)
![failure.png](after/failure.png)
