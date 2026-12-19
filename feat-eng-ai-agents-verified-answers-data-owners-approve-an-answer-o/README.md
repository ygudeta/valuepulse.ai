# Verified answers: data owners approve an answer once and everyone gets it

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/82

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Start clean: remove any earlier verified answers on this product
2. Ask the superhero question in a product chat
3. Verify control under the answer opens the panel prefilled with the question and SQL
4. Add another phrasing, break the SQL: a clear error and nothing is saved
5. Restore the SQL, preview shows the first rows and row count
6. Panel at a small screen width, keyboard reachable
7. Save the verified answer
8. Product page list: question, status Verified, approver, date, use count 0
9. Ask it in other words: Verified badge with approver and date
10. Ask with an extra filter: no badge, a normal answer
11. A near match: normal answer plus Did you mean this verified question?
12. Choose the suggestion: the verified answer with the badge
13. Use count went up once per served answer; normal answers did not change it
14. Monitor and Benchmark items show a Verify control
15. Re-check, Edit and Remove on the entry
16. Scratch copy: a second verified answer that reads factory_test_scratch
17. The scratch copy loses a column the SQL reads: the entry goes to Needs review
18. Re-check while it is still broken: stays Needs review
19. The column is restored: Re-check returns the entry to Verified
20. Ask again: the Verified badge is back
21. Remove the scratch entry: it no longer matches
22. Setup for user 13: give them read access on the product (removed again at the end)

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-ai-agents-verified-answers-data-owners-approve-an-answer-o-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-ai-agents-verified-answers-data-owners-approve-an-answer-o-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-answer.png](after/01-answer.png)
![01-clean-start.png](after/01-clean-start.png)
![02-answer.png](after/02-answer.png)
![02-panel-prefilled.png](after/02-panel-prefilled.png)
![03-panel-error.png](after/03-panel-error.png)
![03-panel-prefilled.png](after/03-panel-prefilled.png)
![04-panel-error.png](after/04-panel-error.png)
![04-panel-preview.png](after/04-panel-preview.png)
![05-panel-preview.png](after/05-panel-preview.png)
![05-panel-small.png](after/05-panel-small.png)
![06-panel-small.png](after/06-panel-small.png)
![06-saved.png](after/06-saved.png)
![07-list-new.png](after/07-list-new.png)
![07-saved.png](after/07-saved.png)
![08-badge.png](after/08-badge.png)
![08-list-new.png](after/08-list-new.png)
![09-badge.png](after/09-badge.png)
![09-no-badge-filter.png](after/09-no-badge-filter.png)
![10-near-match.png](after/10-near-match.png)
![10-no-badge-filter.png](after/10-no-badge-filter.png)
![11-near-match.png](after/11-near-match.png)
![11-suggestion-chosen.png](after/11-suggestion-chosen.png)
![12-list-used.png](after/12-list-used.png)
![12-suggestion-chosen.png](after/12-suggestion-chosen.png)
![13-benchmark-verify.png](after/13-benchmark-verify.png)
![13-list-used.png](after/13-list-used.png)
![13-monitor-verify.png](after/13-monitor-verify.png)
![14-benchmark-verify.png](after/14-benchmark-verify.png)
![14-edit.png](after/14-edit.png)
![14-monitor-verify.png](after/14-monitor-verify.png)
![14-recheck.png](after/14-recheck.png)
![14-removed.png](after/14-removed.png)
![15-after-remove.png](after/15-after-remove.png)
![15-edit.png](after/15-edit.png)
![15-recheck.png](after/15-recheck.png)
![15-removed.png](after/15-removed.png)
![16-after-remove.png](after/16-after-remove.png)
![16-scratch-badge.png](after/16-scratch-badge.png)
![17-needs-review-list.png](after/17-needs-review-list.png)
![17-needs-review-no-badge.png](after/17-needs-review-no-badge.png)
![18-still-needs-review.png](after/18-still-needs-review.png)
![19-rechecked-verified.png](after/19-rechecked-verified.png)
![20-badge-again.png](after/20-badge-again.png)
![21-scratch-removed-no-badge.png](after/21-scratch-removed-no-badge.png)
![21-scratch-removed.png](after/21-scratch-removed.png)
![22-granted.png](after/22-granted.png)
![failure.png](after/failure.png)
