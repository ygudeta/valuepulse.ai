# WorkIQ file search and people picker: searching for % or _ matches the wrong files and people (LIKE wildcards are not escaped)

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/137

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open Work files and create two test folders: factory-test a_b and factory-test axb
2. Search files for _ : only names with a literal underscore should be listed
3. FAILED: search _ listed wrong files: ["AI factory","Chat files","CollabIQ","DecisionIQ","Documents","factory-test a_b","factory-

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-search-like-wildcards-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-search-like-wildcards-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-files-before-search.png](before/01-files-before-search.png)
![02-search-underscore.png](before/02-search-underscore.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Work files and create two test folders: factory-test a_b and factory-test axb
2. Search files for _ : only names with a literal underscore should be listed
3. Search files for a_b : only factory-test a_b, not factory-test axb
4. Search files for % : only files with a literal percent sign in the name are listed
5. Open the Share dialog of factory-test a_b and type _ in the people box
6. Type a_b in the people box: nobody matches
7. Regression: type a normal name fragment and the list still finds the person
8. Regression: close the dialog; an apostrophe or backslash in the file search gives no error, an empty search lists files again
9. Create a test document and open its Comments panel to try the @-mention picker
10. Type @_ : only people with a literal underscore are offered (none in the demo data)
11. Regression: replace with @ana : the picker still offers Ana Analyst

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-search-like-wildcards-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-docs-editor-workiq-search-like-wildcards-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-files-before-search.png](after/01-files-before-search.png)
![02-search-underscore.png](after/02-search-underscore.png)
![03-search-a_b.png](after/03-search-a_b.png)
![04-search-percent.png](after/04-search-percent.png)
![05-context-menu.png](after/05-context-menu.png)
![05-share-submenu.png](after/05-share-submenu.png)
![05-share-underscore.png](after/05-share-underscore.png)
![06-share-a_b.png](after/06-share-a_b.png)
![07-share-normal.png](after/07-share-normal.png)
![08-search-apostrophe-backslash.png](after/08-search-apostrophe-backslash.png)
![08-search-empty.png](after/08-search-empty.png)
![08-search-word.png](after/08-search-word.png)
![09-comment-composer.png](after/09-comment-composer.png)
![09-document-open.png](after/09-document-open.png)
![10-mention-underscore.png](after/10-mention-underscore.png)
![11-mention-normal.png](after/11-mention-normal.png)
![failure.png](after/failure.png)
