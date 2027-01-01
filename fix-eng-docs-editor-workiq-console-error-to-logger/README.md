# WorkIQ failures (team lookup, in-file comments, mention scan, access request) go to Console.Error instead of the app logger

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/139

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open Work files and create a test document: factory-test comments view
2. Open the document: it loads and shows its content
3. Open the Comments panel: it opens with no comments and no error, and the document stays on screen

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-console-error-to-logger-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-console-error-to-logger-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-files-list.png](before/01-files-list.png)
![02-document-open.png](before/02-document-open.png)
![03-comments-panel.png](before/03-comments-panel.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Work files and create a test document: factory-test comments view
2. Open the document: it loads and shows its content
3. Open the Comments panel: it opens with no comments and no error, and the document stays on screen

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-console-error-to-logger-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-console-error-to-logger-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-files-list.png](after/01-files-list.png)
![02-document-open.png](after/02-document-open.png)
![03-comments-panel.png](after/03-comments-panel.png)
