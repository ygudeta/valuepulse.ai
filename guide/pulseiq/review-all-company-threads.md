---
title: "Review all company threads"
description: "For admins: list every PulseIQ thread in the company, filter them, open their details, and delete them."
---

People who may see every thread of the company get an **All company threads** link at the bottom of the PulseIQ sidebar. It opens the **Threads** page, a list of every PulseIQ chat in the company.

## Before you start

- Your role must allow listing all threads. Without it the link doesn't show. Ask your admin (see [Admin](../admin/index.md)).

## Steps

1. Select **PulseIQ** in the top bar.
2. At the bottom of the **Chats** sidebar, select **All company threads**. The **Threads** page opens.
3. Find threads:
   - Type in the search box.
   - Select the filter button and filter by **Sources** (**Product**, **Repository**, **BI Board**, **BI Widget**, **Workflow**, **Query**, **Job**, **Connection**) or **Owners**.
   - Sort by **Name**, **Created**, **Owner** or **Chats**.
4. Select a thread to open it in a side drawer. You can read it and ask further ("Ask PulseIQ").
5. Point to a thread's ⋯ menu for more: **Details**, **Permissions**, **Audit**, **Edit** (name and description) and **Delete**.

[//]: # "screenshot: /threads — the Threads list with the filter menu open"

## Delete several threads

1. Tick the threads, or use select all.
2. Select the delete button (**Delete selected**) and confirm.

[//]: # "verify: bulk delete on /threads posts to the products endpoint (ThreadsList.tsx ListDelete path = products.collection); confirm it deletes threads before relying on it"

## Related

- [Find and open a chat](find-a-chat.md)
- [Share a chat](share-a-chat.md)
