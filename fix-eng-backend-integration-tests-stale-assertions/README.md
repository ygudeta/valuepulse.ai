# Update four stale integration test expectations to current behaviour

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/36

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Real test run with the stale expectations: 22 passed, 4 failed

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-integration-tests-stale-assertions-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-integration-tests-stale-assertions-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-home.png](before/01-home.png)
![01-test-result.png](before/01-test-result.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Access management → Integrations
2. Open the Bridge AI agent integration
3. Add a picture (PNG under 256 KB)
4. Open CollabIQ #ai-factory
5. Open Bridge's conversation: the picture shows next to its messages
6. Remove the picture (cleanup)

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-integration-tests-stale-assertions-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-integration-tests-stale-assertions-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-aimodels.png](after/01-aimodels.png)
![01-home.png](after/01-home.png)
![01-integrations.png](after/01-integrations.png)
![01-test-result.png](after/01-test-result.png)
![02-detail.png](after/02-detail.png)
![02-test-result.png](after/02-test-result.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![04-channel.png](after/04-channel.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![06-removed.png](after/06-removed.png)
![failure.png](after/failure.png)
