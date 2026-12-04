---
title: "Create a dashboard with AI"
description: "Pick a data source, describe the dashboard you need, and let the AI build, explain and save it."
---

The fastest way to build a dashboard is to describe it. The AI picks the metrics, writes the queries, lays out KPI cards, charts, maps and tables, and shows you how it built each part.

## Before you start

- You need a role that can create dashboards. Without it, the **New dashboard** button doesn't appear.
- You need access to at least one source: a data product, a connection (repository) or a saved query.
- Dashboards built on a certified data product with a glossary and ontology use your company's business definitions. See [Data products](../data-products/index.md).

## Steps

1. Click **PulseBI** in the top bar, then click **New dashboard**. The dashboard editor opens full screen with the **Vibe** tab selected.
2. Under **Data sources**, click **Add source** (or **Connect your data**), then pick one:
   - **Product**: a data product, for example *Airline 360*.
   - **Repository**: a table from a connection.
   - **Query**: a saved Explorer query.

   You can add more than one source with **Add another source**.
3. Describe the dashboard in the chat box, for example: *"An on-time performance dashboard for the COO: on-time rate, delays by cause, the worst ten airports on a map, monthly trends."*

   Or click a starter on the empty canvas to put a ready-made prompt in the box: **Executive overview**, **Trends over time**, **A page per area** or **Compare and rank**. You can edit it before you send it.
4. Click **Generate Agentic BI** (or press Enter). You can also dictate the request with the microphone, or use voice chat to hear "Your dashboard is ready" when it finishes.
5. Watch the build. The canvas shows placeholders while the panel on the left shows each step: **Understanding your request**, **Finding the right data**, **Applying your business definitions**, **Mapping to your ontology**, **Designing the dashboard**, **Checking the data** and **Loading live data**.
6. When the build finishes, review the dashboard. Click a step in **How this dashboard was built** to see its details (see below).
7. Click **Save** in the toolbar above the canvas. In the form that opens:
   - **Name** (required).
   - **Description** (optional).
   - **Schedule** (required): when the dashboard refreshes. Choose **How often** (**Hour**, **Day**, **Week**, **Month** or **Custom (cron)**), the time and **Time zone**.
   - **Data**: **Live: query the source when opened** or **Extract: data from the last scheduled refresh**.
8. Click **Save** in the form. You see "*name* : Submitted successfully!" and the dashboard appears in the PulseBI list.
9. Close the editor with the close button in the top-right corner.

[//]: # "screenshot: /bi — dashboard editor with the Vibe tab, Airline 360 as a source, the build trace and the finished dashboard on the canvas"

> **Note:** If you click **Generate Agentic BI** without a source, you see "Add a data source first (e.g. Airline 360) with "+ Add source", then generate." Add a source and try again.

## Read the build trace

The **How this dashboard was built** panel explains the AI's choices so you can check them before you share the dashboard:

- **Understanding your request**: who the dashboard is **For**, the **Leading metric**, what it is **Broken down by**, the **Period** (marked **assumed** if you didn't give one), **Filters**, and **Choices made for you**.
- **Applying your business definitions**: the **Business context used** (business metrics, glossaries, ontology) and, for each metric, whether it is a **Business metric**, from the **Semantic layer** or **Composed by AI**. Click **Show formula** to see a formula. An AI-composed metric shows "Review this AI-composed metric before sharing the dashboard."
- If two definitions of the same metric exist, you see **Two definitions of** *metric*. Mark one as official in the glossary so every dashboard measures it the same way.
- **Mapping to your ontology**: which entities were **Used**, **Connected** or **Not used**, and whether the ontology is **Certified** or **Draft, not yet certified**.
- **Checking the data**: **What the analyst checked**, and findings labelled **likely a data feed change**, **real change in the business** or **cause not confirmed**.
- **Couldn't be built**: widgets the AI planned but couldn't build, with the reason.
- **AI notes**: the model's raw notes.

If the build fails, the error shows on the canvas and in the trace. Click **Try again** to resend the same request.

## Refine the dashboard with AI

You can keep talking to the dashboard in the **Vibe** tab, before or after you save:

1. Type a change, for example *"Add a filter for origin region"* or *"Replace the route table with a map of the 50 busiest routes."*
2. Click **Generate Agentic BI**.
3. Click **Save**, then **Save** in the form, to keep the change.

New widgets go on the page you are looking at. To change a single widget, use **Ask AI to change this widget** instead. See [Add and edit widgets](add-and-edit-widgets.md).

To reopen a saved dashboard in the editor, open it, click **⋯** in the header and choose **Edit**.

## Other ways to start

- From **PulseIQ** chat, when an answer offers to build a dashboard, the editor opens with the prompt and source filled in. [//]: # "verify: label of the create-dashboard action in a PulseIQ answer (chunk action create_dashboard)"
- From **Explorer**, open the **Dashboard** menu on a saved query. Under **Build a dashboard with PulseIQ**, choose **Create new board** to open the editor with that query as its source, or **Add to existing** to add it to a dashboard you pick.
- To build by hand, drag **Widget** from the toolbar onto the canvas. See [Add and edit widgets](add-and-edit-widgets.md).
- To rebuild a Power BI or Tableau dashboard, attach it in the chat box. See [Rebuild a Power BI, Tableau or screenshot dashboard](migrate-a-dashboard.md).

## What happens next

- Live dashboards query the source each time someone opens them. Extract dashboards show the data from the last scheduled refresh until a reader clicks **Extract** in the header.
- The dashboard starts as a **Draft**. To mark it as the governed version, see [Certify a dashboard](certify-a-dashboard.md).
- Until you share it with named people or roles, anyone at your company who can use dashboards can open it. To control who sees it, see [Share a dashboard](share-a-dashboard.md).

## Related

- [Add and edit widgets](add-and-edit-widgets.md)
- [Organize pages, filters and click actions](organize-pages-and-filters.md)
- [Troubleshooting](../troubleshooting.md)
