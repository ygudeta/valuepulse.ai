# One-click huddle in any channel or direct message

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/117

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open CollabIQ chat in #general
2. The Huddle button has a visible label and works from the keyboard
3. Device check: camera off, microphone on, devices can be picked
4. Join huddle: the small call window opens at the bottom right and a card appears
5. Take notes is off by default and the card has no Notes on mark
6. The chat behind the call window still works: type and send a message
7. Collapse and expand the call window
8. Ana joins from the card: the card lists both people
9. Take notes asks for consent, then both see the banner and the card shows Notes on
10. Both leave: the card shows the duration and who took part
11. DM: Ana gets a browser notification; muted, she does not
12. Channel huddle: no browser notification for anyone
13. Ana closes her tab without Leave: she drops off the card within the presence timeout

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-collab-one-click-huddle-in-any-channel-or-direct-messag-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-collab-one-click-huddle-in-any-channel-or-direct-messag-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-general.png](after/01-general.png)
![03-device-check.png](after/03-device-check.png)
![04-in-huddle.png](after/04-in-huddle.png)
![06-chat-while-in-call.png](after/06-chat-while-in-call.png)
![07-collapsed.png](after/07-collapsed.png)
![08-two-in-huddle.png](after/08-two-in-huddle.png)
![09-consent.png](after/09-consent.png)
![09-notes-off.png](after/09-notes-off.png)
![09-notes-on.png](after/09-notes-on.png)
![10-ended.png](after/10-ended.png)
![11-dm-huddle.png](after/11-dm-huddle.png)
![11-dm-muted.png](after/11-dm-muted.png)
![12-channel-huddle-owner.png](after/12-channel-huddle-owner.png)
![13-ana-dropped-off.png](after/13-ana-dropped-off.png)
![13-two-before-close.png](after/13-two-before-close.png)
![ana-channel-huddle-no-notification.png](after/ana-channel-huddle-no-notification.png)
![ana-debug-after-reload.png](after/ana-debug-after-reload.png)
![ana-debug-no-card.png](after/ana-debug-no-card.png)
![ana-dm-muted-no-notification.png](after/ana-dm-muted-no-notification.png)
![ana-dm-notification-clicked-opens-dm.png](after/ana-dm-notification-clicked-opens-dm.png)
![ana-dm-notification-shown.png](after/ana-dm-notification-shown.png)
![ana-notes-banner-off.png](after/ana-notes-banner-off.png)
![ana-notes-banner-on.png](after/ana-notes-banner-on.png)
![failure.png](after/failure.png)
