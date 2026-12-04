---
title: "Sync a folder on your computer"
description: "Link a computer with WorkIQ for desktop so a local folder stays in sync with your WorkIQ files."
---

WorkIQ for desktop (`workiq-sync`) keeps a folder on your computer in sync with WorkIQ. If you add, edit, move or delete files in the synced folder, the same changes happen in WorkIQ, and the other way round.

## Before you start

- Your role needs the **WorkIQ Computer Sync** permission.
- Install WorkIQ for desktop (`workiq-sync`) on the computer. valuepulse has no download link for it: ask your admin for the program for your system (macOS, Windows or Linux).

## Link a computer

1. Select **WorkIQ** in the top bar, then **Computers** in the left rail.
2. Select **Add a computer**.
3. WorkIQ shows a **Pairing code** (valid for a short time, shown as **valid until** a time) and a command that includes it. Select **Copy** to copy the command.
4. On the computer, open a terminal and paste the command. It links the computer and sets the local folder (by default `~/WorkIQ`).
5. Start syncing with `workiq-sync run`.

[//]: # "screenshot: /workiq?view=computers — Add a computer panel with the pairing code and command"

## What happens next

- The computer appears under **Computers** with **Online** or **Offline**, when it last **synced**, and how many **files** it holds. Select **Open** to see its files.
- Changes sync automatically in both directions.

## Stop syncing

1. In **Computers**, select **Stop syncing** on the computer.
2. Confirm with **Stop syncing**.

Its files stay in WorkIQ. The computer stops syncing until it's linked again.

## Related

- [Upload files and folders](upload-files.md)
- [Find and organize files](find-and-organize-files.md)
