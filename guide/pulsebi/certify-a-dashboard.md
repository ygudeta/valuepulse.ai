---
title: "Certify a dashboard"
description: "Ask a colleague to review a dashboard, review and certify one as the governed version, or withdraw a certification."
---

A certified dashboard is the governed version people can trust. Certification is a two-person step: the person who built the dashboard asks a named reviewer, and the reviewer checks it and certifies it.

## Before you start

- Anyone who can open a dashboard can ask for certification while it is a draft (or after it changed since it was certified).
- Only the reviewer named in the request can certify or reject it. You can't review your own request.
- People with edit access can withdraw a certification.

## Ask for certification

1. Open the dashboard, click **⋯** in the header, then **Request certification**. The **Certification** dialog opens.
2. Read **What was checked**. PulseBI runs a set of automatic checks on the dashboard and shows each one with its evidence, grouped as **Business** and **Technical**, with a summary such as "5 of 6 checks pass".
3. Under **Ask for certification**:
   - **Reviewer**: choose a colleague from **Choose who should certify it…**.
   - **Review type**: **Business** (are these the right numbers, definitions and audience for the decision?) or **Technical** (are the sources, joins, filters and calculations right?).
   - Optional: say **Why should this be certified?**
4. Click **Request certification**. You see "Certification requested".

The dashboard now shows **Review requested** in the PulseBI list, and the dialog says "Waiting for *reviewer* (*type* review) to certify it." To cancel, open the dialog again and click **Withdraw my request**.

> **Note:** If no one else is in your company yet, the dialog says "No one else is in your company yet: invite a colleague, then ask them to review." Click **Invite in Users** to invite someone.

![Certification dialog with the checks, a reviewer picked and Review type Business](../images/pulsebi/certify-a-dashboard-1.webp)

## Review and certify a dashboard

1. On the PulseBI page, open the **Needs review** tab and open the dashboard.
2. Click **⋯** in the header, then **Needs review**. The dialog shows "Assigned to *you* · *type* review".
3. Read **What was checked** and open any check to see its evidence.
4. Under **You confirm**, tick both items:
   - Key totals reconcile with the source system or finance close
   - Filters, time window and audience are right for how this board will be used
5. Add a note: **What did you check?** If any check fails, the note is required: **Some checks fail: say why this board can still be trusted (required)**.
6. Click **Certify** (or **Certify this version** for a dashboard that changed after it was certified). You see "Certified: marked as the governed version".

To send it back instead, click **Reject request**.

## What happens next

- The dashboard shows **Certified** in the list and on the trust badge in its header, with "Certified by *name*".
- If someone edits a certified dashboard, it shows **Changed since certified** and "Certified by *name*, then edited: the sign-off may not hold for this version". Ask for certification again to certify the new version.
- The **History** section of the dialog keeps every request, certification, rejection and withdrawal, with notes.

## Withdraw a certification

1. Open the dashboard, click **⋯**, then **Certification**.
2. Click **Withdraw certification**. You see "Certification withdrawn".

## Check trust as a reader

Click the trust badge in the dashboard header to see whether every check passes ("Every check passes" or "*n* checks need attention"), who certified it, **Data as of** and **Sources**. Click **Open certification** for the full dialog.

## Related

- [Share a dashboard](share-a-dashboard.md)
- [Find and open a dashboard](find-a-dashboard.md)
- [Data products](../data-products/index.md)
