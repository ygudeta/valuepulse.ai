---
title: "Set a KPI alert"
description: "Get an email when a KPI card on a dashboard crosses a threshold you set."
---

A KPI alert watches one KPI card. On the schedule you choose, PulseBI runs the card's saved query again and emails you, or the people you pick, when the value crosses your threshold. No one else's view of the dashboard changes.

## Before you start

- You need permission to view the dashboard.
- The dashboard needs at least one KPI card. If it has none, the tab says "This dashboard has no KPI cards to watch."

## Steps

1. Open the dashboard, click **⋯** in the header, then **Alerts & subscriptions**.
2. Click the **KPI alerts** tab, then **New alert**.
3. In **KPI to watch**, choose the KPI card. Its current value shows underneath, for example "Now: 77.9%".
4. In **Alert when it is**, choose **below**, **at or below**, **above**, **at or above**, **equal to** or **not equal to**.
5. Type the **Threshold**. For a percentage KPI, type the percent, for example `75` for 75%.
6. In **Check every**, choose **15 min**, **30 min**, **1 h**, **3 h**, **6 h**, **12 h** or **1 day**.
7. In **Email**, choose:
   - **When it starts (once until it clears)**: one email when the condition becomes true, and no more until it clears.
   - **Every check while it holds**: an email at every check while the condition is true.
8. Under **Send to**, pick people, teams or roles. If you pick no one, the alert goes to you.
9. Check the summary line, for example "Email when On-Time Rate is below 75%, checked every 1 h."
10. Click **Save**.

![KPI alerts tab with a new alert on On-Time Performance below 75% and its summary line](../images/pulsebi/set-a-kpi-alert-1.webp)

## Manage alerts

Each alert in the list shows its condition, **now** *value*, how often it is checked and when it was last checked, who it goes to (**To**) and who set it up (**set up by**). On your own alerts you can:

- Click **Check now** to run the check at once. You see "The condition is met: the alert was sent" or "Checked: the condition isn't met right now".
- Click **Edit** or **Delete**.

The alert's recent checks show whether each one was **sent to** someone, **still met, not sent again**, or **not met**. Recipients who can't open the dashboard are listed as "Skipped (can't open the dashboard)".

## Related

- [Subscribe people to a dashboard by email](subscribe-to-a-dashboard.md)
- [Use filters and explore a dashboard](explore-a-dashboard.md)
