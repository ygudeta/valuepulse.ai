# Faster first load and large lists across the app

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/114

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Measure the production build on the slow profile: home page cold, then the five list screens
2. Open the app on the slot
3. Open Products
4. Open Work board
5. Open Audit log
6. Open Chat
7. Open Jobs

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-frontend-faster-first-load-and-large-lists-across-the-app-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-frontend-faster-first-load-and-large-lists-across-the-app-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-home.png](before/02-home.png)
![03-products.png](before/03-products.png)
![04-work-board.png](before/04-work-board.png)
![05-audit-log.png](before/05-audit-log.png)
![06-chat.png](before/06-chat.png)
![07-jobs.png](before/07-jobs.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the app cold on the home page
2. Open Products: a page of rows, the list says how many rows there are
3. Open Docs (wiki): the editor chunk loads now, not on the home page
4. Open the Work board: first page only, with a Show more button
5. Press Show more: the next page loads without a reload
6. Switch the Work page to the List view
7. Keyboard on the Work list: focus a row, arrow keys and Page Down move through rows
8. Open Audit log: a labelled page of rows
9. Open Chat: a labelled page of rows
10. Open Jobs: a labelled page of rows

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-frontend-faster-first-load-and-large-lists-across-the-app-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-frontend-faster-first-load-and-large-lists-across-the-app-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-home.png](after/01-home.png)
![02-products.png](after/02-products.png)
![03-docs-lazy-editor.png](after/03-docs-lazy-editor.png)
![03-work-board-show-more.png](after/03-work-board-show-more.png)
![03-work-board.png](after/03-work-board.png)
![04-work-board-next-page.png](after/04-work-board-next-page.png)
![04-work-board-show-more.png](after/04-work-board-show-more.png)
![04-work-board.png](after/04-work-board.png)
![05-work-board-next-page.png](after/05-work-board-next-page.png)
![05-work-list-view.png](after/05-work-list-view.png)
![06-audit-log.png](after/06-audit-log.png)
![06-work-board-keyboard.png](after/06-work-board-keyboard.png)
![06-work-list-view.png](after/06-work-list-view.png)
![07-audit-log.png](after/07-audit-log.png)
![07-chat.png](after/07-chat.png)
![07-work-board-keyboard.png](after/07-work-board-keyboard.png)
![08-audit-log.png](after/08-audit-log.png)
![08-chat.png](after/08-chat.png)
![08-jobs.png](after/08-jobs.png)
![09-chat.png](after/09-chat.png)
![09-jobs.png](after/09-jobs.png)
![10-jobs.png](after/10-jobs.png)
