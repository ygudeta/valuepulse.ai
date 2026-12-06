---
title: "Share a dashboard"
description: "Give people or roles access to a dashboard, choose what they can do, set general access for your company, and copy the link."
---

Share a dashboard with named people or roles, or open it to everyone at your company. Each person or role gets an access level.

## Before you start

- You need to own the dashboard, have **Can edit** or higher on it, or be an admin who manages dashboard permissions. Otherwise **Share** doesn't appear in the **⋯** menu.
- Only the owner and admins can give **Can manage**.
- Roles are the groups set up in **Settings** › **Access Management**. See [Admin](../admin/index.md).

## Steps

1. Open the dashboard, click **⋯** in the header, then **Share**. You can also use **Share** from the **⋯** menu on a dashboard card in the PulseBI list.
2. In **Add people or roles…**, type a name and pick a person or role. Press Enter to pick the first match. Add as many as you need.
3. Choose an access level:

   | Level | What they can do |
   | --- | --- |
   | **Can view** | Open the dashboard and use its filters. |
   | **Can view & ask AI** | View, plus ask PulseIQ about the dashboard and its charts. |
   | **Can edit** | Ask AI, plus change the dashboard and share it with others. |
   | **Can manage** | Edit, plus see its audit and decide who has access. |

4. Click **Share**. You see "Shared with *n*".

![Share dialog with the Finance analyst role added, Can view & ask AI selected and General access](../images/pulsebi/share-a-dashboard-1.webp)

## Change or remove access

Under **Who has access**, the owner is listed first, then each person and role. Change a level in the list next to a name, or click **×** (**Remove**) to remove it. A level that was set by hand in the advanced permissions shows as **Custom**.

## Set general access

Under **General access**, choose:

- **Restricted**: only the owner and the people and roles you added can open it.
- **Anyone at the company: can view**
- **Anyone at the company: view & ask AI**

> **Note:** A dashboard that has never been shared is open to anyone at the company who can use dashboards. As soon as you share it with someone, it becomes private to the people you choose, unless you set general access to one of the company options.

## Copy the link

Click **Copy link** at the bottom of the dialog. You see "Link copied". People still need access to open it.

## Advanced: individual permissions

Admins see **Advanced: individual permissions** at the bottom of the dialog. Open it to see and edit each permission grant, including expiry dates. You can also open the same list from the dashboard's **⋯** menu › **Permissions**.

## Related

- [Certify a dashboard](certify-a-dashboard.md)
- [Subscribe people to a dashboard by email](subscribe-to-a-dashboard.md)
- [Admin](../admin/index.md)
