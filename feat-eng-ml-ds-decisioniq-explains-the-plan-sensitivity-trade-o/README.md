# DecisionIQ explains the plan: sensitivity, trade-off curve and why no plan exists

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/109

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the demo scenario's finished run
2. What moves the result: move each limit one step up and down
3. Each bar is its own run: objective minus the reference run
4. Trade-off: operating cost against demand filled
5. Pick a plan on the curve and save it as a scenario
6. A job with a low cap stops there and is labelled approximate
7. Cancel a running job: no further solver run starts
8. An infeasible run: the smallest set of rules that conflict
9. Try this: a copy with the relaxation applied, the original untouched

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-ml-ds-decisioniq-explains-the-plan-sensitivity-trade-o-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-ml-ds-decisioniq-explains-the-plan-sensitivity-trade-o-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-run.png](after/01-run.png)
![02-sensitivity-chart.png](after/02-sensitivity-chart.png)
![02-sensitivity-form.png](after/02-sensitivity-form.png)
![02-sensitivity-progress.png](after/02-sensitivity-progress.png)
![03-bar-run.png](after/03-bar-run.png)
![04-tradeoff-curve.png](after/04-tradeoff-curve.png)
![04-tradeoff-form.png](after/04-tradeoff-form.png)
![05-saved-scenario.png](after/05-saved-scenario.png)
![05-tradeoff-picked.png](after/05-tradeoff-picked.png)
![05-tradeoff-saved.png](after/05-tradeoff-saved.png)
![06-capped-approximate.png](after/06-capped-approximate.png)
![07-cancel-running.png](after/07-cancel-running.png)
![07-cancelled-approximate.png](after/07-cancelled-approximate.png)
![08-conflict.png](after/08-conflict.png)
![08-relaxations.png](after/08-relaxations.png)
![09-copy-solved.png](after/09-copy-solved.png)
![09-try-this-done.png](after/09-try-this-done.png)
