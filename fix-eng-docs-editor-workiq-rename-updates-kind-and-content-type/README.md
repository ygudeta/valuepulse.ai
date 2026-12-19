# WorkIQ rename to a new extension leaves the file's type and content type unchanged

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/103

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open WorkIQ My files
2. Upload a Word file named without an extension
3. Rename it to factory-test notes.docx
4. The file is now a document
5. FAILED: after the rename the file is still kind "other", not "document"

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-rename-updates-kind-and-content-type-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-rename-updates-kind-and-content-type-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-workiq-my-files.png](before/01-workiq-my-files.png)
![02-uploaded-no-extension.png](before/02-uploaded-no-extension.png)
![03-renamed.png](before/03-renamed.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open WorkIQ My files
2. Upload a Word file named without an extension
3. Rename it to factory-test notes.docx
4. The file is now a document
5. Open it in the document editor
6. Clean up: move the test file to trash
7. Upload a video named without an extension
8. Rename it to factory-test clip.mp4
9. Open it: the video player, served as video/mp4
10. Clean up: move the test video to trash

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-rename-updates-kind-and-content-type-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-rename-updates-kind-and-content-type-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-workiq-my-files.png](after/01-workiq-my-files.png)
![02-uploaded-no-extension.png](after/02-uploaded-no-extension.png)
![03-renamed.png](after/03-renamed.png)
![05-document-editor.png](after/05-document-editor.png)
![06-trashed.png](after/06-trashed.png)
![07-video-uploaded-no-extension.png](after/07-video-uploaded-no-extension.png)
![08-video-renamed.png](after/08-video-renamed.png)
![09-video-player.png](after/09-video-player.png)
![10-video-trashed.png](after/10-video-trashed.png)
![failure.png](after/failure.png)
