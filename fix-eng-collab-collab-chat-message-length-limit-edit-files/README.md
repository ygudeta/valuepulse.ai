# CollabIQ chat: the 8,000-character message limit is skipped when editing a message or posting files, and channel topics have no limit

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/66

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open CollabIQ chat
2. Create a factory-test channel
3. Post a short message 'x'
4. Edit the message, paste 20,000 characters, save
5. FAILED: BUG SEEN: a 20,000-character edit was saved

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-collab-chat-message-length-limit-edit-files-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-collab-chat-message-length-limit-edit-files-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-chat.png](before/01-chat.png)
![02-channel.png](before/02-channel.png)
![03-posted-x.png](before/03-posted-x.png)
![04-edit-long.png](before/04-edit-long.png)
![04-edit-result.png](before/04-edit-result.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open CollabIQ chat
2. Create a factory-test channel
3. Post a short message 'x'
4. Edit the message, paste 20,000 characters, save
5. A short edit still works
6. Post a file with an 8,001-character caption: refused
7. Post the file with an 8,000-character caption: posted
8. Set a short topic, then 251 characters (refused), then 250 (saved)
9. Clean up: delete the test message and leave the channel

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-collab-chat-message-length-limit-edit-files-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-collab-chat-message-length-limit-edit-files-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-chat.png](after/01-chat.png)
![02-channel.png](after/02-channel.png)
![03-posted-x.png](after/03-posted-x.png)
![04-edit-long.png](after/04-edit-long.png)
![04-edit-result.png](after/04-edit-result.png)
![05-short-edit-ok.png](after/05-short-edit-ok.png)
![06-file-8001.png](after/06-file-8001.png)
![07-file-8000.png](after/07-file-8000.png)
![08-topic-250.png](after/08-topic-250.png)
![08-topic-251.png](after/08-topic-251.png)
![08-topic-short.png](after/08-topic-short.png)
![09-cleaned.png](after/09-cleaned.png)
