# Unhandled mail and BI errors return the developer exception page: a stack trace with serve

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/41

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open a dashboard link that does not exist
2. Server replied 500 text/plain; reply carries token/stack/headers: YES
3. Open the list of dashboards, then an existing dashboard
4. Existing dashboard: server replied 200
5. Open Mail with the real mail server
6. Folders and messages load (folders replied 200)
7. Open the first message
8. Message opened (replied 200)
9. SIMULATED failure: the browser now receives 503 from mail, as if the mail server dropped
10. The Mail screen gives no message about the failure
11. FAILED: missing dashboard: 500, leak true; mail down: no message on screen

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-n3-unhandled-mail-and-bi-errors-return-t-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-n3-unhandled-mail-and-bi-errors-return-t-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-missing-dashboard.png](before/02-missing-dashboard.png)
![04-existing-dashboard.png](before/04-existing-dashboard.png)
![06-mail-list.png](before/06-mail-list.png)
![08-mail-message.png](before/08-mail-message.png)
![09-mail-down-simulated.png](before/09-mail-down-simulated.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open a dashboard link that does not exist
2. Server replied 404 application/json; reply carries token/stack/headers: no
3. A malformed dashboard link: server replied 404 application/json; carries token/stack/headers: no
4. Open the list of dashboards, then an existing dashboard
5. Existing dashboard: server replied 200
6. Open Mail
7. Test setup: mail points at a local server that accepts but never answers; the app gives up
8. Server replied 503 application/problem+json; sign-in token sent: yes; reply carries token/stack/headers: no
9. The Mail screen says: The mail server isn't reachable.

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-n3-unhandled-mail-and-bi-errors-return-t-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-n3-unhandled-mail-and-bi-errors-return-t-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-missing-dashboard.png](after/02-missing-dashboard.png)
![03-malformed-link.png](after/03-malformed-link.png)
![05-existing-dashboard.png](after/05-existing-dashboard.png)
![07-mail-down.png](after/07-mail-down.png)
![08-mail-down.png](after/08-mail-down.png)
