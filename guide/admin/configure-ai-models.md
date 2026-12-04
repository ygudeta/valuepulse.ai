---
title: "Configure AI models"
description: "See which model each AI feature runs on, change the company default, override a feature's model or token cap, and connect model providers."
---

The **AI Models** page shows which model each AI feature runs on. You can override a model or cap its output tokens where you need to; everything else follows your company default and the platform routing.

## Before you start

- You need permission to list AI models to open the page, and permission to update AI models to change anything. Without it, the page is read-only.
- To use a provider's models, the provider must be connected first (see [Connect a model provider](#connect-a-model-provider)).

## Read the page

1. Open the gear icon and choose **AI Models**.
2. The summary at the top shows:
   - **Company default**: the model used when a feature has no override, with its **Max output** if set.
   - **Last 30 days**: estimated cost (**est.**), tokens and calls.
   - **Overrides**: how many components are overridden.
3. Below, AI features ("components") are grouped in sections, each with a count of how many are **in use**. Expand a section with its arrow. Each row shows the **Component**, the **Model** it runs on and where that choice comes from (hover to see **Last call ran on**), **Max output** (**Auto** when not capped) and its **Last 30 days** usage, or **Not used yet**.
4. Use search, the filter (by **Types**, **Sections**, **Tiers** or **Providers**) and sort (**Name**, **Tier**, **Type**) in the header to find a component.

[//]: # "screenshot: /aimodels — summary cards and one expanded section of components"

> **Note:** Costs are estimates from catalog prices, not from your provider's bill.

## Change the company default

1. In the **Company default** card, select **Change**.
2. In the **Company default** dialog, open **Model**, pick a provider, then pick a model from its list.
3. Optionally set **Max output tokens** (256–64,000). Leave it empty for automatic.
4. Select **Save**.

To go back to the platform's choice, select **Reset** on the card.

## Override one component

1. On the component's row, select **Override**.
2. The **Override model and tokens** dialog shows what it runs on **Without an override**.
3. Under **Model**, pick a provider and then a model. Or leave the model as is (**Inherited**) and only set a cap.
4. Optionally set **Max output tokens**. The dialog shows the model's **Limits of tokens** (**Context**, **Output**) and **Pricing per 1M tokens** (**Input**, **Output**, **Cache**).
5. Select **Save**.

To remove the override, select **Reset** on the row. Hover over it to see the model the component will go back to. In the dialog, **Use the inherited model** clears just the model.

Example: Maya Chen caps the dashboard builder's output tokens at 8,000 to keep costs predictable, and leaves its model inherited.

## Connect a model provider

1. In the page header, select **Providers**. The **Model providers** dialog opens.
2. Find the provider with **Find a provider** and select it. Its status shows, for example **Connected**, **Not connected**, **Included** or **Check settings**.
3. Fill in its settings, such as the API key. Saved secrets show **Saved (leave empty to keep)**.
4. Select **Test** to check the connection, or **Save & test** to save and check.

Once connected, its models can be picked when overriding any AI component.

## Related

- [PulseIQ](../pulseiq/index.md)
- [Update company settings](company-settings.md)
