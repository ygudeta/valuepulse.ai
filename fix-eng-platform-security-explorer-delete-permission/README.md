# DELETE /explorer removes any saved query in the company without a permission check

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/32

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open Explorer
2. Empty id list is rejected with 400
3. Owner saves and deletes their own query
4. Second user deleting the first user's query (needs two users)

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-explorer-delete-permission-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-explorer-delete-permission-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-explorer.png](before/01-explorer.png)
![03-owner-delete.png](before/03-owner-delete.png)
![04-second-user-untested.png](before/04-second-user-untested.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Setup: a factory-test query of my own is saved in the background
2. The saved query is listed under Queries
3. Open it and choose Delete from its tab menu
4. Confirm the delete
5. The query is gone from the Queries list

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-explorer-delete-permission-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-explorer-delete-permission-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-explorer.png](after/01-explorer.png)
![01-integrations.png](after/01-integrations.png)
![02-detail.png](after/02-detail.png)
![02-queries-list-before-delete.png](after/02-queries-list-before-delete.png)
![03-delete-confirm.png](after/03-delete-confirm.png)
![03-owner-delete.png](after/03-owner-delete.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![04-after-ui-delete.png](after/04-after-ui-delete.png)
![04-channel.png](after/04-channel.png)
![04-queries-list-before-delete.png](after/04-queries-list-before-delete.png)
![04-second-user-untested.png](after/04-second-user-untested.png)
![04-undeletable-id.png](after/04-undeletable-id.png)
![05-after-ui-delete.png](after/05-after-ui-delete.png)
![05-delete-confirm.png](after/05-delete-confirm.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![05-queries-list-after-delete.png](after/05-queries-list-after-delete.png)
![05-second-user-untested.png](after/05-second-user-untested.png)
![06-queries-list-after-delete.png](after/06-queries-list-after-delete.png)
![06-removed.png](after/06-removed.png)
![07-undeletable-id.png](after/07-undeletable-id.png)
![08-second-user-untested.png](after/08-second-user-untested.png)
![failure.png](after/failure.png)
