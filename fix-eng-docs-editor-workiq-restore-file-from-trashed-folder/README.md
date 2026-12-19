# WorkIQ Trash: restoring a file whose folder is also trashed makes it vanish

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/102

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Set up: folder factory-test F holding file factory-test A
2. Open Trash: both the file and its folder are there
3. Restore factory-test A from the Trash
4. Open My files: factory-test A is listed
5. FAILED: locator.waitFor: Timeout 3000ms exceeded.
Call log:
[2m  - waiting for getByText('0 factory-test A.docx').first() to be

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-restore-file-from-trashed-folder-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-restore-file-from-trashed-folder-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-trash-before-restore.png](before/02-trash-before-restore.png)
![03-trash-after-restore.png](before/03-trash-after-restore.png)
![04-my-files.png](before/04-my-files.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Set up: folder factory-test F holding file factory-test A
2. Open Trash: both the file and its folder are there
3. Restore factory-test A from the Trash
4. Open My files: factory-test A is listed at the top level
5. Control: trash only a file inside factory-test G, then restore it
6. Open factory-test G: the file is back inside its folder
7. Clean up the factory-test items

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-restore-file-from-trashed-folder-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-restore-file-from-trashed-folder-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-trash-before-restore.png](after/02-trash-before-restore.png)
![03-trash-after-restore-message.png](after/03-trash-after-restore-message.png)
![04-my-files.png](after/04-my-files.png)
![05-trash-after-restore-control.png](after/05-trash-after-restore-control.png)
![06-folder-g-contents.png](after/06-folder-g-contents.png)
