---
title: "Handle access requests"
description: "Ask for read-only access to a data product, and approve or decline requests from others."
---

When someone can see a data product but not query its data, they can ask for read-only access for a set time. The product's owner or an access approver decides. Approved access ends on its own.

## Before you start

- Anyone can send a request.
- You can decide on a request if you own the product, or if you are an access approver (you hold both the workflow approval permission and the permission to manage access on data products).
- How long access can last depends on the product's sensitivity: up to 90 days for Internal, 30 for Confidential and 14 for Restricted.

## Ask for access

1. Open the request form in one of these ways:
   - On a data product, open its menu and choose **Request data access**.
   - In PulseIQ, when an answer says a product's owner decides who can ask about its data, select **Request access**.
   - In Explorer or on a product's insights, an **Access needed** panel opens when you can't read the data. Select **Request access** (or **Request again** when earlier access has ended).
   - Open **Access Management**, go to **Access requests** and select **Request data access**.
2. Under **Data product or asset**, pick the product. Select **Change** to pick another one, or search with **Search 360 products and assets**.
3. **Access** is **Read only**: you can see its data, ask PulseIQ about it and run queries. Nothing can be changed.
4. Under **Why do you need it?**, describe the work, for example *Q4 on-time performance brief for the ops review*. Write at least a sentence.
5. Under **For how long?**, pick a period (for example **30 days**). The list stops at the longest period the product allows.
6. Select **Send request**.

You get an email when the request is decided. Your requests are on the **My requests** tab, where you can **Withdraw** one that is still **Waiting**.

[//]: # "screenshot: /access/requests — Request data access form with product, reason and duration"

## Approve or decline a request

1. Open the gear icon, choose **Access Management**, then **Access requests**. Approvers land on the **To review** tab.
2. Use the status filter: **Waiting**, **Approved**, **Declined** or **All**. Each row shows **Requested by**, **Data product or asset**, **Why**, **For** (days), **Asked** and **Status**.
3. On a waiting request, select **Approve** or **Decline**.
4. To approve: in **Approve read access**, check **Access ends on** (it starts at the period they asked for; you can shorten or extend it within the product's limit), add an optional note, and select **Approve**.
5. To decline: in **Decline the request**, write **Why it's declined**. The requester sees it. Select **Decline**.

[//]: # "screenshot: /access/requests — To review tab with a waiting request and the Approve and Decline buttons"

## What happens next

- Approved: the requester gets read-only access to the product's data until the end date, and an email. The grant shows on [Data access](grant-data-access.md#see-and-change-existing-access) as **Request #** with its end date.
- Declined: the requester gets an email with your note. They can send a new request.
- Access requests also appear as workflows under **Operations › Workflows**, where approvers can approve or reject them too.

## Related

- [Grant data access to a product](grant-data-access.md)
- [Manage domains](manage-domains.md)
- [Track jobs and approve workflows](jobs-and-workflows.md)
