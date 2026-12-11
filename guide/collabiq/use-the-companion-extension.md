---
title: "Record any browser meeting with the CollabIQ Companion"
description: "Install the CollabIQ Companion Chrome extension, connect it to valuepulse, and record a Teams, Zoom or Google Meet call with your microphone."
---

The CollabIQ Companion is a Chrome extension. It records a meeting that runs in a browser tab (Teams, Zoom, Google Meet or Jitsi) together with your microphone. No bot joins the call. When you stop, the recording goes to CollabIQ, which writes the transcript and notes.

## Before you start

- Use Google Chrome, version 116 or later, on a desktop computer.
- The meeting must run in a Chrome tab, not in a desktop app.
- Recording other people may need their consent. Always tell people you are recording.

## Install the extension (once)

1. In valuepulse, open **CollabIQ** › **Recordings** and click **Companion**.
2. In the **CollabIQ Companion** dialog, click **Download the extension** and unzip the file.
3. In Chrome, open `chrome://extensions`, turn on **Developer mode**, click **Load unpacked** and pick the unzipped folder.
4. Pin **CollabIQ Companion** to the Chrome toolbar so it's easy to find (click the puzzle-piece icon, then the pin).

![CollabIQ Companion dialog with the download link, the address and Create a key](../images/collabiq/use-the-companion-extension-1.webp)

## Connect it to valuepulse (once)

1. In the **CollabIQ Companion** dialog in valuepulse, click **Create a key**.
2. Click **Copy** to copy the key. The key is shown once. Keep it private: it can upload recordings as you.
3. Note the address shown in the dialog ("paste it in the extension with this address").
4. Click the **CollabIQ Companion** icon in Chrome.
5. Paste the address into **valuepulse address** and the key into **Companion key**.
6. Click **Connect**.

If the extension says **Can't reach valuepulse at that address.** or **That key isn't valid.**, check the address and create a new key.

> **Note:** The extension can only connect to valuepulse addresses ending in `valuepulse.ai` (or `localhost`). If your company runs valuepulse on its own domain, the extension can't connect and shows **Can't reach ValuePulse at that address.**

> **Note:** A key only works if your role has the **CollabIQ Companion** permission. Without it, the extension says **That key isn't valid.** Ask an admin to add the permission in **Settings** › **Access Management**.

## Record a meeting

1. Join the meeting in a Chrome tab and keep that tab active.
2. Click the **CollabIQ Companion** icon. Under **Record this tab**, check the tab name.
3. Leave **Include my microphone** ticked so your own voice is recorded.
4. Click **● Start recording**.
5. The first time, Chrome opens an **Allow the microphone** page. Allow it; Chrome asks once.
6. The popup shows **Recording** and a timer. The tab keeps playing sound while you record.
7. When the meeting ends, click the icon and click **■ Stop and upload**.

The popup shows **Uploading…**. You can close it; the upload continues.

## What happens next

When the upload finishes, the popup says the recording was uploaded and that the transcript and notes are on the way. The recording appears in **CollabIQ** › **Recordings**. If a CollabIQ meeting was running at that time, the recording is linked to it. See [Watch a recording and use its notes](watch-a-recording.md).

Click **Open my recordings** in the popup to go to your recordings.

## Disconnect or revoke the extension

- In the popup, click **Disconnect** to remove the key from this browser.
- In valuepulse, open **Recordings** › **Companion**. Each key shows when it was **Created** and when it was **last used**. Click **Revoke** to stop a key working, for example if you lose the computer.

## Related

- [Record your screen and camera](record-your-screen.md)
- [Join a video meeting](join-a-video-meeting.md): for CollabIQ's own meetings, PulseIQ can take notes without the extension.
