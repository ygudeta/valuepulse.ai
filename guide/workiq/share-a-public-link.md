---
title: "Share a file with a public link"
description: "Turn on a link that anyone can open without signing in, choose what they can do, and turn it off again."
---

A public link lets people outside valuepulse open a file without signing in, for example a partner airport reviewing a schedule. Public links are off by default.

## Before you start

- You must be an owner of the file.
- Your role needs the **WorkIQ Public Link** permission. Without it, the public option is greyed out.
- Public links work for files, not folders.

## Turn on the link

1. Open the share dialog (**Share** in the editor, or right-click the file and select **Share › Share**).
2. Under **General access**, change **Restricted: only you can open it** to **Anyone with the link, no sign-in needed**.
3. In the list on the right, choose what link holders can do: **Viewer**, **Commenter** or **Editor**.
4. Select **Copy link** and send it.

![Share dialog with General access set to Anyone with the link, no sign-in needed, and the link role](../images/workiq/share-a-public-link-1.webp)

## What link holders see

The link opens a page at `/w/…` with the file name, a badge (**View only**, **Commenter** or **Editor**) and the file in the editor.

- With **Viewer**, editing is blocked. Trying to type shows "This file is view only. Ask the owner for edit access."
- With **Editor**, changes save automatically (**Saving…**, **Saved**).
- With **Commenter**, link holders can add comments in Word, Excel and PowerPoint files and PDFs, and the comments save automatically. The editor doesn't block typing, but changes to the content itself are refused and not saved: the save status just goes blank. Other kinds of files can't be commented on through a link.

A globe icon shows on the file's **Share** button and in **Who has access** in the details panel while the link is on.

## Turn off the link

Open the share dialog and set **General access** back to **Restricted: only you can open it**. Anyone who opens the old link sees "This link was turned off or the file was removed."

The link also stops working if the file is moved to trash, or if the owner's account is deactivated or loses the **WorkIQ Public Link** permission.

## Related

- [Share a file or folder](share-a-file.md)
