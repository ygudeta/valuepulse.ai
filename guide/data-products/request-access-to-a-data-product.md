---
title: "Request access to a data product"
description: "Ask for read-only, time-bound access to a product or asset you can see but not query."
---

Some products are visible to you but their data isn't, for example products whose General access is **Restricted**, and **Confidential** products. You can ask for read-only access for a set time. The product's owner or an access approver decides, and approved access ends on its own.

## Before you start

- You must be able to see the product (it appears on the **Products** page or in search). A **Restricted** product still shows its name, description, owner and sensitivity there, even before you have access.
- If you can already query the product, there's nothing to request.

## Steps

1. Click **Products** in the top bar and find the product.
2. Hover the product's **⋯** menu and choose **Request data access**. The **Access requests** page opens with the **Request data access** form, and the product already picked under **Data product or asset**. Click **Change** to pick another one.
3. **Access** is **Read only**: you can see its data, ask PulseIQ about it and run queries. Nothing can be changed.
4. Under **Why do you need it?**, write at least a sentence, for example "Q4 board brief on delay causes at our hub airports".
5. Under **For how long?**, choose 7, 14, 30, 60 or 90 days. The form shows the end date. Shorter limits apply to stricter products.
6. Click **Send request**. You see "Request sent. You'll get an email when it's decided."

![Request data access form with a product, a reason and 30 days selected](../images/data-products/request-access-to-a-data-product-1.webp)

> **Note:** You can also open the form from **Settings** › **Access Management** › **Access requests**, and click **Request data access**. If you open a product in Explorer without access, Explorer offers the same request.

## Follow your request

On **Access requests**, choose **My requests**. Each request shows its status: **Waiting**, **Approved · until** a date, **Declined** (with the reason), **Withdrawn**, **Expired** or **Removed**. To cancel a waiting request, click **Withdraw**.

## For approvers

Owners and access approvers see new requests under **To review** on the same page. Click **Approve** to choose when access ends (up to the policy's limit) and add an optional note, or **Decline** and say why; the requester sees it. See the [Admin overview](../admin/index.md) for how approvers are set up.

## Related

- [Grant access to a data product](grant-access-to-a-data-product.md)
- [Publish a data product](publish-a-data-product.md): sensitivity levels.
- [Admin overview](../admin/index.md)
