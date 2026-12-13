# Data access request create/withdraw/approve/reject are not written to the audit log

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/40

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open the app
2. Read the audit log facets
3. Check that every request action is listed
4. FAILED: Audit facets lack: request.create, request.withdraw, request.approve, request.reject (have: access.SetTeamPermissions, a

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-data-access-requests-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-data-access-requests-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-home.png](before/01-home.png)
![02-facets.png](before/02-facets.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. A business user asks for read access to a data product
2. They withdraw the request
3. They ask again, and ask for a second product
4. The product owner approves the first request
5. The owner declines the second request with a note
6. Audit log: every request step is there, with who did it and when
7. Opening a row shows the request number and the reviewer's note
8. The product's Audit tab names each step in plain words
9. The declined product's Audit tab shows the rejected request

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-data-access-requests-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-data-access-requests-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-requested.png](after/01-requested.png)
![02-withdrawn.png](after/02-withdrawn.png)
![03-two-pending.png](after/03-two-pending.png)
![04-approved.png](after/04-approved.png)
![05-declined.png](after/05-declined.png)
![06-audit-log.png](after/06-audit-log.png)
![07-audit-log-detail.png](after/07-audit-log-detail.png)
![08-product-audit-tab.png](after/08-product-audit-tab.png)
![09-declined-product-audit-tab.png](after/09-declined-product-audit-tab.png)
![failure.png](after/failure.png)
