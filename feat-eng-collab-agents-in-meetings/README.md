# Meet with AI agents: status updates by voice in CollabIQ meetings

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/25

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open CollabIQ Calendar
2. New event: Standup with agents, tomorrow 9:00
3. Type in the guest picker: people as before, AI agents in their own group below, with a badge
4. Save the event (email delivery is not tested on this slot)
5. Open the event: Atlas, Relay and Tempo each show Accepted
6. Set up: a test work item of Relay's in the 'AI factory' wiki space
7. A standup that starts now: open the meeting room
8. The agents join first; the room is opened more than 90 seconds after their statuses were posted
9. Lobby: the agents join the meeting, but nothing is spoken before you do
10. In the call: 'Mute agent voices' is at the top, with no panel open
11. People: the agents are in the meeting with their name and picture
12. Chat: each agent posts its status from its open work items
13. Typing a question to Relay: told before sending that it is kept and processed by AI
14. Ask Relay: what is left on the org chart? The reply names Relay's work item
15. Ask beyond its role: Relay refuses politely
16. Ask a normal question that mentions 'update': it is answered, not refused
17. A read-only question with a strong word ('is the deploy done?') is answered, not refused
18. Leave the call: a new agent answer afterwards is not spoken
19. No voice service and no browser speech: join a meeting, the agents' messages are still in the chat
20. Audit log: the agents' acceptance, join, status and answers are listed
21. Audit log, searched for acceptance: one row under each agent's account
22. Audit log: who asked and who invited, and the meeting by name, without the question's words
23. Regression: an ordinary meeting with people only has no agents, no agent note and no agent buttons
24. Access management, Agents: add a test agent with an agent role; its one-time client id and secret are blurred
25. Invite the test agent from the calendar: it shows Accepted
26. A3: with the agent's own token, its calendar lists the event
27. A8: with the agent's own token, adding a guest is refused (403) and the guest list is unchanged
28. People only: the guest picker lists people without an AI agent badge
29. People only: after saving, each person shows a pending RSVP (email delivery not tested)
30. Clean up: the agent test meetings are cancelled, the test agent deactivated, the test work item deleted

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-collab-agents-in-meetings-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-collab-agents-in-meetings-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-01-calendar.png](after/01-01-calendar.png)
![03-02-picker-lists-agents.png](after/03-02-picker-lists-agents.png)
![03-02-picker-people-then-agents.png](after/03-02-picker-people-then-agents.png)
![03-02b-picker-agents-group.png](after/03-02b-picker-agents-group.png)
![03-03-three-agents-added.png](after/03-03-three-agents-added.png)
![04-04-saved.png](after/04-04-saved.png)
![05-05-accepted.png](after/05-05-accepted.png)
![06-05b-relay-work-item.png](after/06-05b-relay-work-item.png)
![06-06-lobby.png](after/06-06-lobby.png)
![07-06-lobby.png](after/07-06-lobby.png)
![07-07-agents-in-meeting.png](after/07-07-agents-in-meeting.png)
![08-06-lobby.png](after/08-06-lobby.png)
![08-06b-mute-in-call.png](after/08-06b-mute-in-call.png)
![08-06c-muted.png](after/08-06c-muted.png)
![08-08-agent-status.png](after/08-08-agent-status.png)
![09-06-lobby.png](after/09-06-lobby.png)
![09-06b-mute-in-call.png](after/09-06b-mute-in-call.png)
![09-06c-muted.png](after/09-06c-muted.png)
![09-07-agents-in-meeting.png](after/09-07-agents-in-meeting.png)
![09-09-relay-answer.png](after/09-09-relay-answer.png)
![10-06b-mute-in-call.png](after/10-06b-mute-in-call.png)
![10-06c-muted.png](after/10-06c-muted.png)
![10-07-agents-in-meeting.png](after/10-07-agents-in-meeting.png)
![10-08-agent-status.png](after/10-08-agent-status.png)
![10-10-relay-refuses.png](after/10-10-relay-refuses.png)
![11-07-agents-in-meeting.png](after/11-07-agents-in-meeting.png)
![11-08-agent-status.png](after/11-08-agent-status.png)
![11-08b-kept-note-before-sending.png](after/11-08b-kept-note-before-sending.png)
![11-11-latest-update-answered.png](after/11-11-latest-update-answered.png)
![12-08-agent-status.png](after/12-08-agent-status.png)
![12-08b-kept-note-before-sending.png](after/12-08b-kept-note-before-sending.png)
![12-09-relay-answer.png](after/12-09-relay-answer.png)
![12-12-deploy-question-answered.png](after/12-12-deploy-question-answered.png)
![13-08b-kept-note-before-sending.png](after/13-08b-kept-note-before-sending.png)
![13-09-relay-answer.png](after/13-09-relay-answer.png)
![13-10-relay-refuses.png](after/13-10-relay-refuses.png)
![13-13-audit.png](after/13-13-audit.png)
![14-09-relay-answer.png](after/14-09-relay-answer.png)
![14-10-relay-refuses.png](after/14-10-relay-refuses.png)
![14-11-latest-update-answered.png](after/14-11-latest-update-answered.png)
![14-14-audit-accepted.png](after/14-14-audit-accepted.png)
![14-14-people-picker-no-badge.png](after/14-14-people-picker-no-badge.png)
![15-10-relay-refuses.png](after/15-10-relay-refuses.png)
![15-11-latest-update-answered.png](after/15-11-latest-update-answered.png)
![15-12-deploy-question-answered.png](after/15-12-deploy-question-answered.png)
![15-15-people-picker-no-badge.png](after/15-15-people-picker-no-badge.png)
![16-11-latest-update-answered.png](after/16-11-latest-update-answered.png)
![16-12-deploy-question-answered.png](after/16-12-deploy-question-answered.png)
![16-12b-left-quiet.png](after/16-12b-left-quiet.png)
![16-16-people-rsvp.png](after/16-16-people-rsvp.png)
![17-12-deploy-question-answered.png](after/17-12-deploy-question-answered.png)
![17-12b-left-quiet.png](after/17-12b-left-quiet.png)
![17-13-audit.png](after/17-13-audit.png)
![18-12b-left-quiet.png](after/18-12b-left-quiet.png)
![18-12c-no-speech-messages-in-chat.png](after/18-12c-no-speech-messages-in-chat.png)
![18-14-audit-accepted.png](after/18-14-audit-accepted.png)
![19-12c-no-speech-messages-in-chat.png](after/19-12c-no-speech-messages-in-chat.png)
![19-13-audit.png](after/19-13-audit.png)
![19-15-people-picker-no-badge.png](after/19-15-people-picker-no-badge.png)
![20-13-audit.png](after/20-13-audit.png)
![20-14-audit-accepted.png](after/20-14-audit-accepted.png)
![20-16-people-rsvp.png](after/20-16-people-rsvp.png)
![21-14-audit-accepted.png](after/21-14-audit-accepted.png)
![21-17-new-test-agent.png](after/21-17-new-test-agent.png)
![21-18-test-agent-secret-blurred.png](after/21-18-test-agent-secret-blurred.png)
![22-14b-audit-who-asked.png](after/22-14b-audit-who-asked.png)
![22-14c-audit-who-invited.png](after/22-14c-audit-who-invited.png)
![22-14d-audit-answers.png](after/22-14d-audit-answers.png)
![22-19-test-agent-accepted.png](after/22-19-test-agent-accepted.png)
![23-14e-meeting-without-agents.png](after/23-14e-meeting-without-agents.png)
![24-17-new-test-agent.png](after/24-17-new-test-agent.png)
![24-18-test-agent-secret-blurred.png](after/24-18-test-agent-secret-blurred.png)
![24-20-guest-list-unchanged-after-403.png](after/24-20-guest-list-unchanged-after-403.png)
![25-15-people-picker-no-badge.png](after/25-15-people-picker-no-badge.png)
![25-19-test-agent-accepted.png](after/25-19-test-agent-accepted.png)
![26-16-people-rsvp.png](after/26-16-people-rsvp.png)
![27-20-guest-list-unchanged-after-403.png](after/27-20-guest-list-unchanged-after-403.png)
![28-15-people-picker-no-badge.png](after/28-15-people-picker-no-badge.png)
![29-16-people-rsvp.png](after/29-16-people-rsvp.png)
![failure.png](after/failure.png)
