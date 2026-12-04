---
title: "Add a user"
description: "Create an account for a new person, pick their role and domain, and check what they can do."
---

You can add a person by hand before they sign in for the first time. They then sign in with Google or Microsoft using the email you entered, and land in the account you prepared.

## Before you start

- You need permission to create users. Without it, the **Add** button doesn't show on the Users list.
- Decide which role the person should start with. If you aren't sure, pick the role with the fewest permissions and add more later.
- The email must be the address the person signs in with (for example `daniel.okafor@acmeair.example`).

## Steps

1. Open the gear icon and choose **Access Management**. The **Users** section opens.
2. Select **Add**. The **Add User** dialog opens.
3. Optionally upload a **Profile picture**.
4. Leave **Enabled** on so the person can sign in.
5. Enter the person's **Name** and **E-Mail**.
6. Pick a **Domain**, for example *Flight Operations*. This is the business area the person belongs to.
7. Pick a **Role**. The **Scopes & Permissions** panel lists every permission the role gives, grouped by area.
8. Select **Save**.

[//]: # "screenshot: /access/users — Add User dialog with Name, E-Mail, Domain and Role filled in for Daniel Okafor"

## Give more than the role

After the person appears in the list, select their row to open their page. It has four tabs:

| Tab | What you can do |
|---|---|
| **Permissions** | See everything they can do and where each permission comes from (a role, a team, or **Added**). Filter by **Has**, **Doesn't have** or **All**. Select **Add permissions** to give extra ones. |
| **Roles** | Select **Add role** to give another role. Turn on **Make it their primary role** if it should replace the current primary. Use **Make primary** or the remove button on a role card. |
| **Teams** | See the teams they are in, as **Member**, **Maintainer** or **Inherited**. |
| **Data access** | See data products, tables and connections granted to them or their roles. |

When you select **Add permissions**:

1. On **Select permissions**, tick the permissions you want. Use **Filter areas and permissions…** to find them, or **Select all** in an area. Permissions marked **Already has** are already held. A lock means you don't hold that permission yourself, so you can't give it.
2. Select **Next**.
3. On **Review**, optionally set **Until** (leave it empty to keep the permission until someone removes it) and a **Reason**, such as *Q4 forecasting project*.
4. Select **Add** to confirm.

> **Note:** You can only hand out permissions you hold yourself, and you can't change your own roles or status. If a control is locked, a short message on the person's page explains why.

## What happens next

- The person appears in the Users table with their roles, teams, the number of **Permissions held** and their status.
- The next time they sign in with Google or Microsoft using that email, they get the role and permissions you set.
- Everyone is also in the company's root team, so they get whatever that team holds.

## Related

- [Create a team](create-a-team.md)
- [Create a role and set its permissions](create-a-role.md)
- [Require two-step verification](require-two-step-verification.md)
