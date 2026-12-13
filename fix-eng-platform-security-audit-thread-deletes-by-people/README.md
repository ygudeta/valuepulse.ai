# Deleting threads is recorded in the audit for people, not only AI agents

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/24

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Set up: ask PulseIQ questions, so there are factory-test threads
2. A second person, Bea, signs in and has a thread of their own
3. Bea tries to delete one of the owner's threads: refused
4. Owner, Threads: delete one thread from its menu
5. Threads: select two threads and delete them together
6. The owner selects their own thread and Bea's, and tries both: refused, nothing deleted
7. Access management, Audit log
8. Audit log: who deleted the first thread?
9. Audit log: the second thread of the bulk delete
10. Audit log: the third thread of the bulk delete
11. Audit log: two refused tries on this thread, Bea's and the bulk one
12. Audit log: the refused bulk try on Bea's thread
13. Clean up: each person deletes their own remaining test thread
14. FAILED: audit rows missing: factory-test N28 one: 0 allowed and 0 denied rows, expected 1 and 0; factory-test N28 two: 0 allowed

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-thread-deletes-by-people-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-thread-deletes-by-people-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-single-confirm.png](before/02-single-confirm.png)
![02-single-result.png](before/02-single-result.png)
![02-threads.png](before/02-threads.png)
![03-bulk-confirm.png](before/03-bulk-confirm.png)
![03-bulk-result.png](before/03-bulk-result.png)
![03-denied-single-confirm.png](before/03-denied-single-confirm.png)
![03-denied-single-result.png](before/03-denied-single-result.png)
![04-single-confirm.png](before/04-single-confirm.png)
![04-single-result.png](before/04-single-result.png)
![05-bulk-confirm.png](before/05-bulk-confirm.png)
![05-bulk-result.png](before/05-bulk-result.png)
![05-denied-single-confirm.png](before/05-denied-single-confirm.png)
![05-denied-single-result.png](before/05-denied-single-result.png)
![06-both-still-there.png](before/06-both-still-there.png)
![06-denied-bulk-confirm.png](before/06-denied-bulk-confirm.png)
![06-denied-bulk-result.png](before/06-denied-bulk-result.png)
![08-audit-one.png](before/08-audit-one.png)
![09-audit-two.png](before/09-audit-two.png)
![10-audit-three.png](before/10-audit-three.png)
![11-audit-four.png](before/11-audit-four.png)
![12-audit-bea.png](before/12-audit-bea.png)
![13-cleanup-bea-confirm.png](before/13-cleanup-bea-confirm.png)
![13-cleanup-bea-result.png](before/13-cleanup-bea-result.png)
![13-cleanup-confirm.png](before/13-cleanup-confirm.png)
![13-cleanup-result.png](before/13-cleanup-result.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Before starting: remove test threads left by an earlier run
2. Set up: ask PulseIQ questions, so there are factory-test threads
3. A second person, Bea, signs in and has a thread of their own
4. Bea sends DELETE /threads/{id} for the owner's thread four, first try. Answer: 403
5. Owner, Audit log: one Denied row by Bea for thread four
6. Bea sends DELETE /threads/{id} for the owner's thread four, second try. Answer: 403
7. Owner, Audit log: the second try added a second Denied row
8. Bea sends DELETE /threads with their own thread and the owner's thread five. Answer: 403
9. Audit log: the owner's thread five in Bea's refused bulk delete
10. Audit log: Bea's own thread in the same refused bulk delete
11. Owner deletes their own thread one with the single-thread request
12. The owner sends DELETE /threads/{id} for thread one. Answer: 204
13. Audit log: one Allowed threads.Delete row for thread one
14. Threads: select two threads and delete them together
15. Audit log: the first thread of the bulk delete
16. Audit log: the second thread of the bulk delete
17. Clean up: each person deletes their own remaining test threads

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-thread-deletes-by-people-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-thread-deletes-by-people-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![03-a3-first-owner-still-sees-it.png](after/03-a3-first-owner-still-sees-it.png)
![03-a3-first-refused.png](after/03-a3-first-refused.png)
![03-denied-single-confirm.png](after/03-denied-single-confirm.png)
![03-denied-single-result.png](after/03-denied-single-result.png)
![04-a3-first-audit.png](after/04-a3-first-audit.png)
![04-a3-first-owner-still-sees-it.png](after/04-a3-first-owner-still-sees-it.png)
![04-a3-first-refused.png](after/04-a3-first-refused.png)
![04-single-confirm.png](after/04-single-confirm.png)
![04-single-result.png](after/04-single-result.png)
![05-a3-first-audit.png](after/05-a3-first-audit.png)
![05-a3-second-owner-still-sees-it.png](after/05-a3-second-owner-still-sees-it.png)
![05-a3-second-refused.png](after/05-a3-second-refused.png)
![05-bulk-confirm.png](after/05-bulk-confirm.png)
![05-bulk-result.png](after/05-bulk-result.png)
![06-a3-second-audit.png](after/06-a3-second-audit.png)
![06-a3-second-owner-still-sees-it.png](after/06-a3-second-owner-still-sees-it.png)
![06-a3-second-refused.png](after/06-a3-second-refused.png)
![06-both-still-there.png](after/06-both-still-there.png)
![06-denied-bulk-confirm.png](after/06-denied-bulk-confirm.png)
![06-denied-bulk-result.png](after/06-denied-bulk-result.png)
![07-a3-second-audit.png](after/07-a3-second-audit.png)
![08-a4-bea-still-has-theirs.png](after/08-a4-bea-still-has-theirs.png)
![08-a4-owner-still-has-five.png](after/08-a4-owner-still-has-five.png)
![08-audit-one.png](after/08-audit-one.png)
![09-a4-audit-five.png](after/09-a4-audit-five.png)
![09-audit-two.png](after/09-audit-two.png)
![10-a4-audit-bea.png](after/10-a4-audit-bea.png)
![10-audit-three.png](after/10-audit-three.png)
![11-a1-before.png](after/11-a1-before.png)
![11-audit-four.png](after/11-audit-four.png)
![12-a1-gone.png](after/12-a1-gone.png)
![12-audit-bea.png](after/12-audit-bea.png)
![13-a1-audit.png](after/13-a1-audit.png)
![13-cleanup-bea-confirm.png](after/13-cleanup-bea-confirm.png)
![13-cleanup-bea-result.png](after/13-cleanup-bea-result.png)
![13-cleanup-confirm.png](after/13-cleanup-confirm.png)
![13-cleanup-result.png](after/13-cleanup-result.png)
![14-a2-both-gone.png](after/14-a2-both-gone.png)
![14-a2-bulk-confirm.png](after/14-a2-bulk-confirm.png)
![14-a2-bulk-result.png](after/14-a2-bulk-result.png)
![15-a2-audit-two.png](after/15-a2-audit-two.png)
![16-a2-audit-three.png](after/16-a2-audit-three.png)
![17-cleanup-bea-confirm.png](after/17-cleanup-bea-confirm.png)
![17-cleanup-bea-result.png](after/17-cleanup-bea-result.png)
![17-cleanup-confirm.png](after/17-cleanup-confirm.png)
![17-cleanup-result.png](after/17-cleanup-result.png)
![failure.png](after/failure.png)
