---
title: "Create a calculated field"
description: "Add a formula field to a dashboard, written by you or by AI, check it on the data, and use it in widgets."
---

A calculated field is a formula saved on the dashboard, such as a cancellation rate or a label for high-delay routes. You can write it yourself in SQL or Tableau style, or describe it and let AI write it. Every widget on the dashboard can use it.

## Before you start

- You need permission to edit the dashboard.
- Open the dashboard in the editor, select a widget, and open the **Model** tab. The widget needs a **Semantic** dataset chosen under **Data**.

## Steps

1. Under **Data**, click **Add** under a field slot (for example **Add Y axis**).
2. In the menu, under **Calculated fields**, click **New calculated field…**. The **New calculated field** dialog opens.
3. Write the formula in one of two ways:
   - **Describe it**: type what the field should calculate, for example *"share of flights that were cancelled"*, then click **Write formula**. AI writes the formula from the dataset's fields and values and checks it on the data.
   - **Formula**: type it yourself. Click a field in the **Find a field** list to insert it as `[Field]`.
4. Enter a **Name**, for example *Cancellation rate*.
5. Optional: set **Use as** (**Automatic**, **Measure (aggregated)** or **Breakdown (per row)**) and **Show as** (**Number**, **Percent (0-1)** or **Currency**).
6. Click **Check**. PulseBI runs the formula on the dashboard's data and shows the result **On all rows:**, or the **Most common values:** for a per-row field.
7. Click **Save field**. The field is added to the slot.
8. Click **Apply**, then **Save** the dashboard.

![New calculated field dialog with a described field, the written formula and the Check result](../images/pulsebi/create-a-calculated-field-1.webp)

## Formula syntax

Formulas accept SQL or Tableau style:

- Fields in brackets: `[Arrival Delay]`
- Aggregates: `SUM`, `AVG`, `COUNTD` and others. An aggregate makes a measure; without one, the formula gives a value per row.
- Conditions: `IF … THEN … ELSE … END`, `IIF(test, a, b)`, `ZN(x)`
- Levels of detail: `{FIXED [Field] : SUM([Value])}`. These are computed over all rows, before dashboard filters.

Example: `SUM(IIF([Cancelled] = 1, 1, 0)) / COUNT([Flight ID])`

## Edit or delete a calculated field

1. Click **Add** under any field slot.
2. Under **Calculated fields**, hover over the field and click the pencil (**Edit**) or the bin (**Delete**).
3. After an edit, when widgets use the field, you see "Saved. Rebuild the widgets that use it to see the change:" followed by their names. Select each of those widgets and click **Apply**.

You can't delete a field that widgets still use. PulseBI shows "*name* is used by *widgets*: remove it from those widgets first". Remove the field from those widgets, then delete it.

## Related

- [Add and edit widgets](add-and-edit-widgets.md)
- [Add quick calculations, trend lines and forecasts](add-quick-calculations-and-analytics.md)
