---
title: "Troubleshooting and FAQ"
description: "Fixes for the problems people hit most often, and short answers to common questions."
---

Find your symptom below. If nothing here helps, send your administrator the page address, what you did and the exact
message you saw.

## Signing in

**I lost my phone and can't get the two-step verification code.**
On the **Two-step verification** page, select **Use a recovery code** and enter one of the codes you saved when you
set it up. Each code works once. If you have no codes left, ask an administrator to reset your two-step verification
(see [Require two-step verification](admin/require-two-step-verification.md)). Then set it up again under
**Sign-in security**.

**I keep seeing a banner asking me to set up two-step verification.**
Your company requires it by a date. Open your avatar menu, choose **Sign-in security** and follow
[Set up your own two-step verification](admin/set-up-two-step-verification.md). After the date you must set it up
before you can continue.

**I signed in but see almost nothing in the top bar.**
New people start with a role that has few or no permissions. The top bar only shows modules your role and teams
allow. Ask an administrator to add you to the right team or role (see [Add a user](admin/add-a-user.md)).

## Finding data

**I can't find a data product a colleague told me about.**
It may be **Restricted**: only its domain's groups can find it. Ask the product owner or an administrator to share it
with you. Also check the spelling in search (**Ctrl K** / **⌘ K**).

**I can see a product but not its data.**
Its **Insights** tab, Explorer and PulseIQ tell you that you need access. Open the product's options and choose
**Request data access**. See [Request access to a data product](data-products/request-access-to-a-data-product.md).

**Explorer says "Table not found."**
Every product built on that table is hidden from you, so the table is hidden too. Request access to a product that
contains it.

**My access ended.**
Approved requests end on their own. Send a new request, or ask the owner to extend it in
**Access Management › Data access**.

## PulseIQ

**PulseIQ says "Not connected" or "Couldn't connect".**
The live connection to PulseIQ dropped. Reload the page. If an answer was being made, it keeps going and opens in the
chat when it is ready.

**The answer says "You can see X, but not its data yet".**
You don't have data access to that product. Use the **Request access** link in the answer.

**Deep research takes a long time.**
Deep research plans several queries and cross-checks them, so it takes a few minutes. For a quick answer, turn it off
and ask again. In Work mode, say which product to use and add "no web research" to keep it short.

**Selecting Stop doesn't stop the answer.**
This is a known issue. Wait for the answer to finish, or start a **New chat**.

**Save to Google Drive fails for a Drive connection I set up earlier.**
Open **Connectors**, find Google Drive and reconnect it so it gets permission to save files. Then try again. See
[Connect your apps](pulseiq/connect-apps.md).

## WorkIQ

**I can't edit a file someone shared with me.**
You have view or comment access. Ask the owner for edit access, or use
[Request access to a file](workiq/request-access-to-a-file.md).

**Changes I make through a public link with comment access don't save.**
A **Commenter** link can only add comments, and only in Word, Excel and PowerPoint files and PDFs. The editor still lets
you type, but any change to the content itself is refused and not saved, and the **Saved** status next to the badge
disappears. Add comments only, or ask the owner for an **Editor** link or to share the file with your account.

**I want to save a WorkIQ file to Google Drive or SharePoint.**
That option is only on files PulseIQ makes in a chat. For other files, download the file and upload it. See
[Download a file](workiq/download-a-file.md).

## PulseBI

**My dashboard has no filter bar.**
Filters are added when PulseIQ builds the board. A board you build by hand can't get filters yet. Build the board with
AI, or ask PulseIQ to add filters. See [Create a dashboard with AI](pulsebi/create-a-dashboard-with-ai.md).

**My Power BI or Tableau file "has expired".**
Uploaded files are kept for a few hours only. Attach the file again. See
[Rebuild a Power BI, Tableau or screenshot dashboard](pulsebi/migrate-a-dashboard.md).

**I can't pause a subscription or alert.**
There is no pause control yet. Delete the subscription or alert and add it again later.

## DecisionIQ

**The scenario says the ontology is a draft.**
DecisionIQ runs on a certified ontology. Ask the product's owner to review and certify the ontology from the
product's **Ontology** view. See [Ontology](ontology/index.md).

**The result says "infeasible".**
No plan meets every rule and target at once. Relax a target or a decision rule, or raise a limit, then run again. See
[Run a scenario and read the results](decisioniq/run-a-scenario.md).

## CollabIQ

**The Companion extension won't connect.**
Check that you entered your valuepulse address in the extension and that you are signed in. Then select
**Companion** in **Recordings**. See [Use the companion extension](collabiq/use-the-companion-extension.md).

## FAQ

**Who can approve my access request?**
The product's owner, and people who can both approve workflows and manage product permissions. You never approve your
own request.

**Why is a number on a certified board different from my query?**
Check the board's trust badge and its sources, then compare the definition in the product's **Glossary**. Certified
boards use the glossary's certified definitions, which may filter or round differently.

**Does PulseIQ use data I can't see?**
No. PulseIQ, Explorer, PulseBI, WorkIQ and DecisionIQ all check your access before reading data.

**Where are my chats?**
In the left menu on **PulseIQ**. Files you made in Work mode are under **Work**, in folders by data product. See
[Find and open a chat](pulseiq/find-a-chat.md).

**Which AI model answers my questions?**
Your administrator picks the models on the **AI Models** page. See
[Configure AI models](admin/configure-ai-models.md).
