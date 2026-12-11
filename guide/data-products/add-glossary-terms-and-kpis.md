---
title: "Add glossary terms and KPIs"
description: "Write or generate a product's glossary: its business terms, rules and KPIs in plain language."
---

A glossary explains a product's terms and rules in business language, and lists the KPIs the product supports. PulseIQ and PulseBI use it as business context, so answers and dashboards use your definitions, for example what counts as an "on-time" flight.

## Before you start

- To write or change the glossary you need the **Edit glossary** permission on the product. To draft it with AI you need **Generate glossary with AI**. Both are part of the **Editor** and **Steward** access levels.
- The AI drafts the glossary from the table's columns and sample rows, so the product's tables must have data.

## Open the glossary

1. Click **Products** in the top bar.
2. Hover the product's **⋯** menu and choose **Glossary**. The product opens on the **Glossary** tab.

## Start a glossary

If the product has no glossary, you see "No glossary yet" and two buttons:

- **Generate with AI**: the AI drafts the glossary from the columns and sample rows. If it can't (for example the table has no rows), the reason is shown on the page.
- **Write it yourself**: opens an empty editor.

[//]: # "screenshot: /products — Glossary tab with 'No glossary yet' and the Write it yourself / Generate with AI buttons"

## Add or change terms and KPIs

1. On the **Glossary** tab, open the round button at the bottom right and choose **Compose**.
2. Edit the text. A good glossary has:
   - **Terms**: one line per business term and what it means, for example "**Block time**: minutes from gate departure to gate arrival".
   - **Business rules**: rules people must apply, for example "Exclude cancelled flights from on-time performance".
   - **KPIs**: a table of the KPIs the product supports, with a category, the KPI names and a description. You can add a **Formula** column (also read as **Calculation**, **Expression** or **SQL**). When PulseBI builds a dashboard, or PulseIQ answers a question, it uses that formula for the KPI, unless a saved KPI or a semantic measure with the same name exists: those already-tested definitions take precedence.

     | Category | KPI | Description | Formula |
     | --- | --- | --- | --- |
     | Punctuality | On-time performance | Share of operated flights that arrive within 15 minutes of schedule | `COUNT(arr_delay <= 15) / COUNT(operated flights)` |
     | Reliability | Cancellation rate | Share of scheduled flights that were cancelled | `cancelled / scheduled` |

3. Click **Save**.

## Regenerate with AI

Choose **Generate** from the round button to draft the glossary again.

- If nobody has edited the glossary yet, the new draft replaces it ("Glossary regenerated").
- If a person owns the glossary, the AI's version is kept aside: "Saved as a suggested update: your glossary is unchanged". A banner "The AI has a suggested update" appears. Click **Preview** to read it, then **Accept update** or **Dismiss**.

## See the product's KPIs

Choose **Insights** in the product's **⋯** menu. The tab shows **Key Performance Indicators** and **Trust & Reliability Metrics** for the product, with charts. Use the print button to save it as a PDF.

## What happens next

- Editing the glossary marks a certified glossary as "Changed since certified" until it is reviewed again. See [Certify a data product](certify-a-data-product.md).
- In PulseBI, a metric without a definition shows "No definition yet. Add it to the glossary so everyone uses the same formula."

## Related

- [Certify a data product](certify-a-data-product.md)
- [Browse and profile tables](browse-and-profile-tables.md): column and value meanings.
- [PulseIQ overview](../pulseiq/index.md)
- [PulseBI overview](../pulsebi/index.md)
