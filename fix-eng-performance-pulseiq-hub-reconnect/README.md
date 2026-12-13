# PulseIQ chat never reconnects after an AgentHub disconnect; input stuck on 'Connecting...'

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/34

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open the home page (PulseIQ chat) and wait for the connection
2. A3: the transport in use is logged on connect
3. A4: drop the connection for 5 s: the chat reconnects by itself within 30 s
4. Ask a question, then lose the connection before the answer arrives
5. A5: unreachable for longer than the last retry: within 90 s it reads 'Not connected' with a Reconnect button
6. FAILED: A5 'Not connected' within 90 s: placeholder was "Connecting..." after 90s

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-performance-pulseiq-hub-reconnect-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-performance-pulseiq-hub-reconnect-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-connected.png](before/01-connected.png)
![03-reconnected-by-itself.png](before/03-reconnected-by-itself.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the home page (PulseIQ chat) and wait for the connection
2. A3: browser console on connect shows "info: hub_transport /hubs/search ServerSentEvents"
3. A10: on a healthy connection a question shows 'Working', then an answer and 'Ask further'
4. A4: drop the connection for 5 s: the chat reconnects by itself within 30 s, without a reload
5. Ask a question, then lose the connection before the answer arrives
6. A7: the dropped-answer notice has an enabled 'Try again' even while disconnected
7. A5: unreachable past the last retry: within 90 s it reads 'Not connected' with a Reconnect button
8. A6: restore the network and click Reconnect: the chat connects and the input is usable
9. A8: Try again shows the saved answer, with no reload and the question only once
10. A8: when no answer was saved, 'Try again' reconnects and asks the question again, once
11. A9: six sessions (this one and five more tabs) each ask; four lose the connection mid-answer
12. A9: every session ends with an answer, by itself or after one click; none stays stuck
13. A3: when only long polling works, the console logs a warning
14. A3: warning: hub_transport /hubs/search LongPolling (fell back to long polling: it can miss the server's timeout under load)
15. A10: switch to Work mode and ask for a one page document
16. A10: reload the page: the Work run is picked up again and finishes

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-performance-pulseiq-hub-reconnect-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-performance-pulseiq-hub-reconnect-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-connected.png](after/01-connected.png)
![01-integrations.png](after/01-integrations.png)
![02-detail.png](after/02-detail.png)
![02-transport-logged.png](after/02-transport-logged.png)
![03-healthy-answered.png](after/03-healthy-answered.png)
![03-healthy-working.png](after/03-healthy-working.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![03-reconnected-by-itself.png](after/03-reconnected-by-itself.png)
![04-channel.png](after/04-channel.png)
![04-connecting.png](after/04-connecting.png)
![04-reconnected-by-itself.png](after/04-reconnected-by-itself.png)
![05-not-connected-with-reconnect.png](after/05-not-connected-with-reconnect.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![05-try-again-enabled.png](after/05-try-again-enabled.png)
![06-not-connected-with-reconnect.png](after/06-not-connected-with-reconnect.png)
![06-removed.png](after/06-removed.png)
![06-try-again-enabled.png](after/06-try-again-enabled.png)
![07-not-connected-with-reconnect.png](after/07-not-connected-with-reconnect.png)
![07-reconnected-by-button.png](after/07-reconnected-by-button.png)
![08-answer-after-try-again.png](after/08-answer-after-try-again.png)
![08-reconnected-by-button.png](after/08-reconnected-by-button.png)
![09-answer-after-try-again.png](after/09-answer-after-try-again.png)
![10-asked-again-answered.png](after/10-asked-again-answered.png)
![10-asked-again.png](after/10-asked-again.png)
![10-dropped-nothing-saved.png](after/10-dropped-nothing-saved.png)
![11-six-asked.png](after/11-six-asked.png)
![12-A9-session-1.png](after/12-A9-session-1.png)
![14-long-polling-warning.png](after/14-long-polling-warning.png)
![15-work-running.png](after/15-work-running.png)
![16-work-finished.png](after/16-work-finished.png)
![16-work-reattached.png](after/16-work-reattached.png)
![A9-session-2.png](after/A9-session-2.png)
![A9-session-3.png](after/A9-session-3.png)
![A9-session-4.png](after/A9-session-4.png)
![A9-session-5.png](after/A9-session-5.png)
![A9-session-6.png](after/A9-session-6.png)
![failure.png](after/failure.png)
