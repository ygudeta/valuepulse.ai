---
title: "Connect your apps"
description: "Connect your mail, files, calendar and work tools so PulseIQ can use them in answers and save files to them."
---

Connectors let PulseIQ search and read your apps when you ask, for example your Gmail, Google Drive, Outlook, Teams, Jira or Notion. It only creates or changes something (a Google Doc, a Sheet, a file in Drive) when you ask it to. Each connection is yours: PulseIQ uses your account and your access.

## Before you start

- Some apps must first be set up by an admin. Their card says "Not set up on this server yet: an admin needs to add the sign-in app's permissions." and **Connect** is unavailable.

## Open Connectors

Use any of these:

- Select the **+** button next to the composer, point to **Connectors**, then select **Connect apps** (or **Manage connectors** if you already connected some).
- On a new chat, when **Needs your attention** says **You're all caught up**, select **Manage apps**.

The **Connectors** window lists apps in groups: **Google Workspace**, **Microsoft 365**, **Work tools**, **Design**, **Customers**, **Communication**, **Automation**, **Developer** and **Custom**. Type in **Search apps** to filter.

![Connectors window with the Google Workspace and Microsoft 365 groups](../images/pulseiq/connect-apps-1.webp)

## Connect an app

1. Find the app and select **Connect**.
2. What comes next depends on the app:
   - **Most apps** (Google, Microsoft, Atlassian, Notion and others): you go to the app's sign-in page. Sign in and allow access. You return to PulseIQ, which shows "Connected. Ask PulseIQ about it now."
   - **GitHub**: paste a personal access token in "Paste the token" and select **Connect**. The card explains which token to create.
   - **Slack, Salesforce, HubSpot, Asana, Box**: these need an app your company creates in that vendor's console. The card explains the steps and shows the **Redirect URL** to register (with a copy button). Enter the **Client ID** and **Client secret** and select **Connect**. Usually an admin does this once.
3. The card shows **Connected**, your account and how many tools PulseIQ can use.

## Add a custom MCP server

1. In the **Custom** group, on **Custom MCP server**, select **Add**.
2. Enter a **Name (optional)**, the server URL (for example `https://example.com/mcp`) and a **Token (optional; sign-in is detected)**.
3. Select **Add server**.

## What happens next

- PulseIQ uses your connected apps automatically when they can help. You don't pick them per question. The **Answered from** chip shows **Your apps** when it used them.
- **Needs your attention** starts listing emails to answer and today's meetings from your connected mail and calendar.
- Connected Google Drive and OneDrive & SharePoint let you save Work files there. See [Save a file to Google Drive, OneDrive or SharePoint](save-to-google-drive-or-microsoft-365.md).

## Fix or remove a connection

- **Needs permission**: you left some boxes unticked on Google's screen. The card names what's missing. Select the refresh button ("Sign in again to grant new permissions") and tick every box.
- **Sign in again**: the connection expired. Select **Reconnect**.
- To remove a connection, select **Disconnect**.

## Related

- [Ask a question in chat](ask-a-question.md)
- [CollabIQ](../collabiq/index.md)
