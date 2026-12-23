# Databricks run-without-paging query hides its error: the result has no message and the log line is mislabelled

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/125

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. App opens (context only)
2. Running the fix tests against main (before the fix)
3. Bug: blocked and failed queries come back with ErrorMessage = null, and the failure is not logged through the logger

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-text-to-sql-databricks-without-paging-report-error-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-text-to-sql-databricks-without-paging-report-error-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-app.png](before/01-app.png)
![03-tests-fail-on-main.png](before/03-tests-fail-on-main.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. App opens (context only, this screen does not exercise the fix)
2. UNTESTED in the UI: the Databricks failure path cannot be reached while the login is expired
3. Running the repository tests for the fix (proof is the test run, not this screen)
4. Tests passed: blocked query and warehouse failure now report Success=false and an error message

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-text-to-sql-databricks-without-paging-report-error-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-text-to-sql-databricks-without-paging-report-error-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-app.png](after/01-app.png)
![02-untested-note.png](after/02-untested-note.png)
![04-tests-passed.png](after/04-tests-passed.png)
![failure.png](after/failure.png)
