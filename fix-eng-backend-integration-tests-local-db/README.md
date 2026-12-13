# Integration tests run against the local test database, not a deleted cloud host

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/37

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open the app
2. Hangfire dashboard still requires authentication

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-integration-tests-local-db-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-integration-tests-local-db-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-app.png](before/01-app.png)
![02-hangfire-auth.png](before/02-hangfire-auth.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the app: it loads
2. Visit the background-jobs dashboard (/hangfire) without signing in: refused (HTTP 401)

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-integration-tests-local-db-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-integration-tests-local-db-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-app.png](after/01-app.png)
![02-hangfire-auth.png](after/02-hangfire-auth.png)
