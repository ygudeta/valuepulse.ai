# Scheduled AI tasks

## User need
An analyst or manager who asks PulseIQ the same question every week (for example "What was the cancellation rate by route?") wants it to run on its own and land where their team already works, so nobody has to remember to re-ask. They also want to be told when a number crosses a line ("cancellations above 2%") without watching it, and to compare this week's answer with last week's.

## Journey
1. In PulseIQ, ask a question and get an answer that has a number or table in it. In the answer's action bar (`AnswerActions`), choose **Schedule**.
2. The Schedule dialog opens with the question pre-filled and a name suggested from it. Under **When**, choose **Weekly**, a weekday and a time, and the time zone (defaults to the user's). Daily and Monthly are also offered. A second option, **When a condition is met**, takes a comparison (`>`, `>=`, `<`, `<=`, `=`) and a number, checked against the answer's headline number on a check interval the user picks (hourly, daily).
3. Under **Send to**, choose a CollabIQ channel (here `#airline-360`), a direct message to a person, or email to a person in the organization. Channels list only those the user can post in.
4. Choose **Save**. The task appears under **Scheduled tasks** with its cadence in words, the next run time, the destination and its status.
5. In the task's row, choose **Run now**. The question runs immediately as the task's creator.
6. Open `#airline-360` in CollabIQ. A message from the task shows the task name, the answer, the time, and a link to the task.
7. Open the task's **History**. A new run row shows the time, "Run now" as trigger, the status, the delivered answer, the SQL used, and where it was sent.
8. The user can also **Pause** (and **Resume**), **Edit** (question name, schedule, condition, destination) and **Delete** the task, and open any past run to compare it with another run.

Expected at the end: the answer is posted in `#airline-360`, and the task's history lists the run with its answer, SQL and timestamp.

## What happens on each run
- The saved question is asked again through the normal PulseIQ path, as the person who created the task, so that person's data access applies. If they lose access to the data, or leave, the run does not send and the task shows "Paused: no access" with the reason.
- The answer (text and table), the SQL, the time and the trigger (schedule, condition, run now) are stored with the run. Answers are never invented: if PulseIQ cannot answer, the run is recorded as failed with the reason and nothing is posted as an answer.
- For a condition task, the headline number is read from the answer. The delivery happens only when the condition is met; every check is still recorded (value, met or not met) so the history shows the trend. A task that stays met does not repeat the message on every check: it sends when the condition turns met, then again only after it has been not-met in between.
- A message that can't be delivered (channel gone, person not found, no mailbox) is recorded on the run with the reason. The answer is still stored.
- Email goes only to an existing CollabIQ mailbox: a run never creates one, for the recipient or the creator; a missing mailbox is a delivery failure with that reason.
- A channel post depends on the creator's data access and on the creator still being able to post in the channel, not on each member's PulseIQ permission. A direct message or email names one person, who must be able to use PulseIQ on the data product.
- The link back to the task uses the app's public address (`Collab:AppUrl`, the existing setting all CollabIQ notifications use, set by the deploy kit); without it the link is site-relative and still opens the task in the app.
- Pause, edit and delete wait for a run that is posting, so a pause or delete is never overtaken by a post that started after it, and two checks of one condition at the same time send one alert. A Run now whose request is cancelled is still recorded, with the reason.
- Runs are driven by the existing Hangfire recurring-job machinery and the shared schedule rules (`ScheduleRules`, `RecurringSchedules`), in the same way as dashboard alerts and emailed dashboards (`BoardDeliveryService`). No second scheduler.
- Delivery uses existing CollabIQ services: channel posts (`CollabChatService`) and in-platform mail (`CollabMailService`). Direct messages use the existing direct-channel mechanism.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.

- A1 The answer's action bar has a **Schedule** button; it opens a dialog with the question pre-filled.
- A2 The dialog offers Daily, Weekly (with weekday) and Monthly (with day) at a time and time zone, and "When a condition is met" with a comparison and number.
- A3 Destinations offered: a CollabIQ channel the user can post in, a person as DM, a person as email. Nothing else.
- A4 Saving with a missing question, schedule, destination or an invalid condition number shows a plain-language error and saves nothing.
- A5 A saved task appears in the Scheduled tasks list with its cadence in words, next run time, destination and status.
- A6 **Run now** posts the answer in the chosen channel (`#airline-360`) within one minute, from the task, with a link back.
- A7 Each run (scheduled, condition check or run now) is stored with the answer, SQL, timestamp, trigger, status and delivery result, and is listed in the task's History, newest first.
- A8 A weekly task whose time has come is run by the background job without any user action, and the next run time then moves forward by a week.
- A9 A condition task sends only when the condition is met, records the checked value on every check, and does not resend while it stays met.
- A10 **Pause** stops all runs; **Resume** restarts them; a paused task is shown as paused. **Edit** changes take effect on the next run.
- A11 A user sees and manages only their own tasks; another user in the same organization cannot read, run, edit or delete them (404). Users in other organizations cannot either.
- A12 A run executes with the creator's data access; when the creator no longer has access to the question's data, nothing is sent and the task shows why.
- A13 A failed run (PulseIQ error, delivery error) is recorded with a readable reason, posts no made-up answer, and the next scheduled run still happens.
- A14 The user can open two runs in the history and see their answers side by side.
- A15 Delete removes the task and its schedule from Hangfire; no more runs happen. Past messages already sent remain in CollabIQ.
- A16 The dialog and list work with the keyboard and a screen reader (labelled fields, announced errors and status) and on a narrow screen.
- A17 Existing dashboard alerts, emailed dashboards and other recurring jobs still run unchanged.

## Metric
Share of saved scheduled tasks still active after 4 weeks, and the number of scheduled runs delivered per week, per organization. Failed runs per week stays under 5% of runs. Fewer repeat manual questions for the same text.

## Out of scope
- Scheduling things other than a PulseIQ question (dashboards and reports already have their own delivery).
- Delivery to Slack, Teams, SMS, webhooks or external email addresses.
- Sharing a task with other people, or tasks owned by a team.
- Conditions that combine several numbers, or a condition on a text answer.
- Charts or file attachments in the message; the message holds the text and a table.
- Changing how PulseIQ produces answers.

## Risk
Probably touches: a new store for tasks and runs and a recurring job registration in `Program.cs`. If the task or run data needs an EF database migration (rather than the document store used by `BoardDeliveryService`), the owner approves it. Otherwise none: no auth, access policy, secrets, settings, CI or deployment changes. Runs must use the creator's access rules, never a service identity with wider reach.
