---
title: "Subscribe people to a dashboard by email"
description: "Email a dashboard on a schedule to people, teams or roles, with every KPI, each page's findings and the deck attached."
---

An email subscription sends a dashboard on a schedule. Each email has today's number for every KPI, each page's findings, a link to open the dashboard and, if you choose, the full deck as a PDF or PowerPoint file.

## Before you start

- You need permission to view the dashboard.
- Only people who can open the dashboard receive it. Anyone on the list who can't open it is skipped.

## Steps

1. Open the dashboard, click **⋯** in the header, then **Alerts & subscriptions**.
2. On the **Email subscriptions** tab, click **New subscription**.
3. Set the schedule:
   - **How often**: **Daily**, **Weekdays**, **Weekly** or **Monthly**.
   - **Day**: for **Weekly**, the day of the week.
   - **Day of the month**: for **Monthly**, a day from 1 to 28.
   - **Time**: the hour, in your time zone (shown next to the label).
4. Under **Send to**, search for people, teams or roles and pick them. You are on the list by default. A team or role shows how many people it has, for example *Finance analysts · team · 4 people*.
5. Choose **Attach the dashboard deck**: **PDF (every chart, as in the export)**, **PowerPoint (editable charts)** or **No attachment**.
6. Optional: type a **Note to include (optional)**.
7. Click **Save**. You see "Saved".

![Email subscription form: weekly on Monday at 8:00, a role and two people, PowerPoint attached and a note](../images/pulsebi/subscribe-to-a-dashboard-1.webp)

## Manage subscriptions

Each subscription in the list shows its schedule, **To** *who*, **next** *date* and **set up by** *who*. On your own subscriptions you can:

- Click **Send now** to send it at once. You see "Sent to" and the names.
- Click **Edit** to change it, or **Delete** to remove it.

A subscription marked **Paused** doesn't send on its schedule. valuepulse pauses a subscription when the person who set it up no longer has an account or can no longer open the dashboard; the reason shows under it, for example "The person who set this up can no longer open the dashboard; it was paused." Saving it again with **Edit** doesn't resume it. Delete it and create a new one.

## What happens next

- Teams and roles are expanded when the email is sent, so new members get it too.
- The email is built from the dashboard's data at send time, as the person who set it up.
- If the PDF can't be produced, the PowerPoint file is attached instead.

## Related

- [Set a KPI alert](set-a-kpi-alert.md)
- [Export a dashboard](export-a-dashboard.md)
- [Share a dashboard](share-a-dashboard.md)
