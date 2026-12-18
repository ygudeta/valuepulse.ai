# CollabIQ: the organizer can leave their own meeting chat and then cannot open it again

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/67

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open Meetings
2. Open the meeting chat from the meeting
3. Organizer tries to leave their own meeting chat (leave call, no button exists)
4. Open the meeting chat again from the meeting
5. FAILED: Leave was not refused clearly (status 200)

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-collab-meeting-chat-organizer-cannot-leave-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-collab-meeting-chat-organizer-cannot-leave-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-meeting-listed.png](before/01-meeting-listed.png)
![02-meeting-chat-open.png](before/02-meeting-chat-open.png)
![03-leave-answer.png](before/03-leave-answer.png)
![04-meeting-chat-after.png](before/04-meeting-chat-after.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Meetings
2. Open the meeting chat from the meeting
3. The meeting chat header has no Leave button
4. Organizer tries to leave their own meeting chat (leave call, no button exists)
5. Open the meeting chat again from the meeting
6. A normal private channel still shows Leave and can be left

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-collab-meeting-chat-organizer-cannot-leave-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-collab-collab-meeting-chat-organizer-cannot-leave-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-meeting-listed.png](after/01-meeting-listed.png)
![02-meeting-chat-open.png](after/02-meeting-chat-open.png)
![03-meeting-chat-no-leave.png](after/03-meeting-chat-no-leave.png)
![04-leave-answer.png](after/04-leave-answer.png)
![05-meeting-chat-after.png](after/05-meeting-chat-after.png)
![06-channel-has-leave.png](after/06-channel-has-leave.png)
![06-channel-left.png](after/06-channel-left.png)
