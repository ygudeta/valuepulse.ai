# Chat: deleting or editing an already-deleted message corrupts the thread reply count and re-indexes the deleted text

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/135

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open Chat and create a test channel
2. Open the thread: it has 3 replies
3. Delete reply 3 from its message menu: 2 replies remain
4. Replay the same delete request for that reply (double click, retry, second tab)
5. Try to edit the deleted reply
6. Reload the channel: the thread still says 2 replies
7. FAILED: replayed delete answered 200, expected 404

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-chat-edit-after-delete-guard-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-chat-edit-after-delete-guard-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-channel-3-replies.png](before/01-channel-3-replies.png)
![02-thread-3-replies.png](before/02-thread-3-replies.png)
![03-thread-2-replies.png](before/03-thread-2-replies.png)
![04-replay-sent.png](before/04-replay-sent.png)
![06-channel-after-replay.png](before/06-channel-after-replay.png)
![06-thread-after-replay.png](before/06-thread-after-replay.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Chat and create a test channel
2. Open the thread: it has 3 replies
3. Delete reply 3 from its message menu: 2 replies remain
4. Replay the same delete request for that reply (double click, retry, second tab)
5. Try to edit the deleted reply
6. Reload the channel: the thread still says 2 replies
7. Edit a live reply from its message menu: it saves and shows (edited)
8. Delete a live reply once: the count drops by exactly 1 (2 to 1)
9. Delete a live top-level message from its menu

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-chat-edit-after-delete-guard-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-chat-edit-after-delete-guard-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-channel-3-replies.png](after/01-channel-3-replies.png)
![02-thread-3-replies.png](after/02-thread-3-replies.png)
![03-thread-2-replies.png](after/03-thread-2-replies.png)
![04-replay-sent.png](after/04-replay-sent.png)
![06-channel-after-replay.png](after/06-channel-after-replay.png)
![06-thread-after-replay.png](after/06-thread-after-replay.png)
![07-live-reply-edited.png](after/07-live-reply-edited.png)
![08-live-reply-deleted-1-left.png](after/08-live-reply-deleted-1-left.png)
![09-top-level-deleted.png](after/09-top-level-deleted.png)
