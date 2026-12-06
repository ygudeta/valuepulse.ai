---
title: "Choose where WorkIQ files are stored"
description: "Store your company's WorkIQ files in your own Amazon S3, Azure Data Lake Storage or Google Cloud Storage, or on the server with a scheduled cloud copy."
---

By default WorkIQ keeps files on the valuepulse server. An admin can point WorkIQ at your company's own cloud storage instead, or keep files on the server and copy them to the cloud on a schedule. This is a company-wide setting; people don't pick storage per file.

## Before you start

- Your role needs the **WorkIQ Storage Manage** permission. Without it, the **WorkIQ storage** card doesn't appear on the Connections page.
- To add a storage connection you also need permission to create connections.
- Have the bucket or container ready, plus credentials that can write, read and delete objects in it:

| Storage | Resource fields | Authentication options |
| --- | --- | --- |
| **Amazon S3** | **Bucket**, **Region**, **Folder prefix** (optional), **Custom endpoint (S3-compatible)** (optional) | **Access key** (**Access key ID**, **Secret access key**) or **Server IAM role** |
| **Azure Data Lake Storage** | **Storage account**, **Container (file system)**, **Folder prefix** (optional) | **Account key**, **SAS token** or **Connection string** |
| **Google Cloud Storage** | **Bucket**, **Project ID** (optional), **Folder prefix** (optional) | **Service Account** (key fields) or **Access key** (HMAC keys) |

## Add a storage connection

1. Select the gear icon, then **Settings › Connections**.
2. Select **Add**. (If the WorkIQ storage card has no connections to choose from, it shows a button **Add an Amazon S3 or Azure Data Lake Storage connection** that opens the same dialog.)
3. In the **Connection** dialog, enter a **Name**, for example "Acme Air – WorkIQ files".
4. In **Platform**, pick **Amazon S3**, **Azure Data Lake Storage** or **Google Cloud Storage**.
5. Fill in the **Resource** fields and choose the **Authentication** method, then enter the **Credentials**.
6. Select **Test**. When you see "Testing succeeded. You can save!", select **Save**.

Storage connections hold files only. valuepulse doesn't read metadata from them like it does for databases.

![Add Connection dialog with Platform set to Amazon S3 and the Bucket, Region and folder fields](../images/workiq/choose-where-files-are-stored-1.webp)

## Choose the destination

1. On **Settings › Connections**, select the **WorkIQ storage** card to expand it. Its summary shows where files go now.
2. Pick one option:
   - **Cloud storage (S3 or ADLS)**: files are stored directly in a storage connection. Pick it in **Choose a storage connection**. Google Cloud Storage connections are listed here too.
   - **Local drive, copied to the cloud**: files are stored on the server and copied to a storage connection on a schedule. Pick **Copy to** *connection* and how often (**every** 15 min, 1 h, 6 h or 24 h), or **No cloud copy**.
3. Select **Test and save**. WorkIQ writes, reads back and deletes a test object before it saves.

You can also get here from WorkIQ: select **Manage storage** under the **Storage** meter in the left rail.

![WorkIQ storage card expanded with Cloud storage (S3 or ADLS) selected](../images/workiq/choose-where-files-are-stored-2.webp)

## What happens next

- "Saved. New files go to this destination; existing files stay where they are." Existing files are not moved.
- Each new version is stored under the connection's folder prefix and labelled with the company, file, version and owner, so you can find it in the bucket.
- With a scheduled copy, the card shows **Last copied** and how many versions are **waiting to copy**. Select **Sync now** to copy straight away. If a copy fails, the card shows **Copy failed** and the error.
- Owners can see each file's exact path under **Storage** in the file's details. See [See a file's details, sources and storage location](view-file-details-and-lineage.md).

## Related

- [Admin guide](../admin/index.md)
- [Troubleshooting](../troubleshooting.md)
