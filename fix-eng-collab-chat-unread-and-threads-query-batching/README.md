# Chat unread badge and Threads list run one database query per conversation on every refresh

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/136

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Seed 5 factory-test channels, each with a thread
2. Open Chat: launcher badge with 5 channels
3. Open the Threads tab with 5 channels
4. Add 45 more channels (50 in total)
5. Launcher badge with 50 channels
6. Threads tab with 50 channels

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-chat-unread-and-threads-query-batching-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-chat-unread-and-threads-query-batching-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-launcher-5.png](before/02-launcher-5.png)
![03-threads-5.png](before/03-threads-5.png)
![05-launcher-50.png](before/05-launcher-50.png)
![06-threads-50.png](before/06-threads-50.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Seed 5 factory-test channels, each with a thread
2. Open Chat: launcher badge with 5 channels
3. Open the Threads tab with 5 channels
4. Add 45 more channels (50 in total)
5. Launcher badge with 50 channels
6. Threads tab with 50 channels

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-chat-unread-and-threads-query-batching-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-chat-unread-and-threads-query-batching-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-launcher-5.png](after/02-launcher-5.png)
![03-threads-5.png](after/03-threads-5.png)
![05-launcher-50.png](after/05-launcher-50.png)
![06-threads-50.png](after/06-threads-50.png)
![failure.png](after/failure.png)
