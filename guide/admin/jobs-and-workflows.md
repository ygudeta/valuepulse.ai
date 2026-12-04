---
title: "Track jobs and approve workflows"
description: "Check scheduled and running jobs, run or pause them, and approve or reject workflow requests."
---

Two pages in the **Settings** menu help you keep the platform running: **Jobs** shows background work such as catalog syncs and scheduled refreshes, and **Operations › Workflows** holds requests that need an approval, such as publishing a data product or getting data access.

## Before you start

- **Jobs** shows in the menu if you can list jobs. Running, editing or deleting a job needs the matching job permissions.
- **Workflows** shows if you can list workflows. Approving or rejecting needs the workflow approve or reject permission.

## Track jobs

1. Open the gear icon and choose **Jobs**.
2. The list shows each job's **Name**, **Source** (a **Product**, **Repository**, **BI Board** or **Connection**), **Owner**, **Created** date and **Latest Runs**. Filter by **Status** (**Completed**, **Queued**, **Failed**…), **Sources** or **Owners**.
3. Open a job to see its **Schedule**, **Tasks** and **Runs**, with each run's start time, **Duration** and whether it was **Auto** or **Manual**.
4. On the job, select **Run now** to start it. On a task, the **Pause** and **Start** buttons (shown as tooltips on the icons) stop and resume it. [//]: # "verify: whether Pause/Start apply to the job schedule or to individual tasks"
5. From a job's options menu, select **Edit** to change its **Name** and **Schedule** in **Update job**, then **Save**. **Delete** removes the job.

[//]: # "screenshot: /jobs — Jobs list with Latest Runs and the status filter"

## Approve or reject a workflow

1. Open the gear icon and choose **Operations › Workflows**.
2. The list shows each request's **Initiative**, **Created** date, **Status**, **Product** and **Applicant**. Filter by **Status** (**Approved**, **Pending**, **Rejected**, **Escalated**, **Expired**), **Applicant** or **Products**.
3. Open a request to see its **Details**: **Status**, **Expiry**, **Applicant**, **Product** and, for product requests, **Expected gains** and the **Timeline**. Data access requests show **Access**, the number of days and **Why**, with **See who has access**.
4. From the request's options menu, select **Approve** or **Reject**.
5. In the dialog, write a **Description** of your decision (required). When approving, you can set an **Expiry** date.
6. Select **Approve** or **Reject** at the bottom of the dialog.

[//]: # "screenshot: /workflows — Approve dialog with Description and Expiry"

> **Note:** For data access requests, the [Access requests](handle-access-requests.md) page is simpler: it shows only those requests and lets you set the end date directly.

## Related

- [Handle access requests](handle-access-requests.md)
- [Data products](../data-products/index.md)
