# REST/UI ontology action requests are not audited (only MCP request_action and applied writ

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/33

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Note what the audit log holds before the request
2. Open the product's ontology
3. Open the Aircraft rows
4. Request 'Ground aircraft' on one row (factory-test)
5. Decline the pending request
6. Open Access management → Audit log
7. Both the request and the decline are now on the audit log
8. FAILED: no new action.request event on the audit log

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-ontology-action-requests-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-ontology-action-requests-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-actions-panel.png](before/01-actions-panel.png)
![01-actions.png](before/01-actions.png)
![01-audit-before.png](before/01-audit-before.png)
![02-actions-panel.png](before/02-actions-panel.png)
![02-request.png](before/02-request.png)
![02-rows.png](before/02-rows.png)
![03-request-form.png](before/03-request-form.png)
![03-rows.png](before/03-rows.png)
![04-declined.png](before/04-declined.png)
![04-pending.png](before/04-pending.png)
![04-request-form.png](before/04-request-form.png)
![05-audit-search.png](before/05-audit-search.png)
![05-declined.png](before/05-declined.png)
![05-pending.png](before/05-pending.png)
![06-audit-search.png](before/06-audit-search.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Audit log: the second user's two requests are listed as pending
2. The owner approves one request and declines the other
3. The owner undoes the approved change (the data is back as it was)
4. Audit log: approve, reject and undo are now listed, by the person who did each
5. The owner adds a factory-test action that needs no approval
6. The owner runs it on a row; it is applied at once
7. Audit log: the request is listed as auto-applied
8. The owner undoes the change and removes the factory-test action

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-ontology-action-requests-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-ontology-action-requests-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-actions.png](after/01-actions.png)
![01-audit-requests.png](after/01-audit-requests.png)
![01-detail-request-pending.png](after/01-detail-request-pending.png)
![01-integrations.png](after/01-integrations.png)
![02-approved.png](after/02-approved.png)
![02-declined.png](after/02-declined.png)
![02-detail.png](after/02-detail.png)
![02-request-untested.png](after/02-request-untested.png)
![02-request.png](after/02-request.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![03-reject.png](after/03-reject.png)
![03-undone.png](after/03-undone.png)
![04-audit-decisions.png](after/04-audit-decisions.png)
![04-audit-reject.png](after/04-audit-reject.png)
![04-channel.png](after/04-channel.png)
![04-detail-approve.png](after/04-detail-approve.png)
![04-detail-reject.png](after/04-detail-reject.png)
![04-detail-undo.png](after/04-detail-undo.png)
![05-auto-action-added.png](after/05-auto-action-added.png)
![05-auto-new-action.png](after/05-auto-new-action.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![05-untested-auto-applied.png](after/05-untested-auto-applied.png)
![06-auto-request.png](after/06-auto-request.png)
![06-removed.png](after/06-removed.png)
![07-auto-audit.png](after/07-auto-audit.png)
![08-auto-removed.png](after/08-auto-removed.png)
![08-auto-undone.png](after/08-auto-undone.png)
![failure.png](after/failure.png)
