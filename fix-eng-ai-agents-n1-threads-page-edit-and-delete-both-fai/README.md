# Threads page Edit and Delete both fail with 405 (frontend uses PUT /threads/{id} and DELET

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/20

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Drawer: rename a thread with ... > Edit > Save
2. After a reload: the new name is there and the description is unchanged
3. Change the description and Save, then reload
4. Clear the description and Save, then reload
5. Drawer: ... > Delete > Delete
6. Row menu: ... > Edit > Save updates the row
7. Row menu: ... > Delete removes the row
8. Tick two threads and use the toolbar Delete
9. PulseIQ sidebar (A11): untested in this run because earlier checks failed
10. FAILED: A1: Save: PUT answered 405 | A3: locator.click: Timeout 30000ms exceeded. | A2: locator.click: Timeout 30000ms exceeded.

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-n1-threads-page-edit-and-delete-both-fai-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-n1-threads-page-edit-and-delete-both-fai-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-A1-failed.png](before/01-A1-failed.png)
![01-edit-name.png](before/01-edit-name.png)
![02-A3-failed.png](before/02-A3-failed.png)
![03-A2-failed.png](before/03-A2-failed.png)
![04-A2-failed.png](before/04-A2-failed.png)
![05-A5-failed.png](before/05-A5-failed.png)
![05-drawer-delete-confirm.png](before/05-drawer-delete-confirm.png)
![06-A4-failed.png](before/06-A4-failed.png)
![07-A6-failed.png](before/07-A6-failed.png)
![08-A7-failed.png](before/08-A7-failed.png)
![08-bulk-confirm.png](before/08-bulk-confirm.png)
![08-two-ticked.png](before/08-two-ticked.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Drawer: rename a thread with ... > Edit > Save
2. After a reload: the new name is there and the description is unchanged
3. Change the description and Save, then reload
4. Clear the description and Save, then reload
5. Drawer: ... > Delete > Delete
6. Row menu: ... > Edit > Save updates the row
7. Row menu: ... > Delete removes the row
8. Tick two threads and use the toolbar Delete
9. PulseIQ sidebar: rename, pin and delete still work

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-n1-threads-page-edit-and-delete-both-fai-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-n1-threads-page-edit-and-delete-both-fai-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-edit-name.png](after/01-edit-name.png)
![01-integrations.png](after/01-integrations.png)
![01-saved.png](after/01-saved.png)
![02-after-reload.png](after/02-after-reload.png)
![02-detail.png](after/02-detail.png)
![03-A2-failed.png](after/03-A2-failed.png)
![03-description-kept.png](after/03-description-kept.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![04-channel.png](after/04-channel.png)
![04-description-cleared.png](after/04-description-cleared.png)
![05-drawer-delete-confirm.png](after/05-drawer-delete-confirm.png)
![05-drawer-deleted.png](after/05-drawer-deleted.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![06-removed.png](after/06-removed.png)
![06-row-renamed.png](after/06-row-renamed.png)
![07-row-deleted.png](after/07-row-deleted.png)
![08-bulk-confirm.png](after/08-bulk-confirm.png)
![08-bulk-deleted.png](after/08-bulk-deleted.png)
![08-two-ticked.png](after/08-two-ticked.png)
![09-sidebar-deleted.png](after/09-sidebar-deleted.png)
![09-sidebar-pinned.png](after/09-sidebar-pinned.png)
![09-sidebar-renamed.png](after/09-sidebar-renamed.png)
![failure.png](after/failure.png)
