# Board list headline shows negative money as "$-1.2M" instead of "-$1.2M"

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/120

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Set up a test dashboard with a loss (factory-test)
2. Open the Dashboards list: the loss headline reads $-1.2M (sign after the symbol)
3. FAILED: Bug shown: the negative currency headline reads "$-1.2M" instead of "-$1.2M"

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-bi-viz-board-headline-negative-currency-sign-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-bi-viz-board-headline-negative-currency-sign-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-loss-headline-wrong-sign.png](before/02-loss-headline-wrong-sign.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Set up test dashboards (factory-test)
2. Open the Dashboards list and find the test boards
3. A6: negative currency headline reads -$1.2M on the Loss board
4. A7: positive currency headline still reads $1.2M, with no sign
5. A7: percent and plain-number headlines are unchanged
6. A8: hover the Loss board card: the extra numbers show -$340 and -$82K

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-bi-viz-board-headline-negative-currency-sign-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-bi-viz-board-headline-negative-currency-sign-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![03-loss-headline.png](after/03-loss-headline.png)
![04-profit-headline.png](after/04-profit-headline.png)
![05-percent-headline.png](after/05-percent-headline.png)
![06-loss-extra-numbers.png](after/06-loss-extra-numbers.png)
![failure.png](after/failure.png)
