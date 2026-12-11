---
title: "Read an answer's tabs"
description: "Switch between the chart, table, SQL, ontology and lineage views of a data product answer."
---

A data product answer shows its result on a card. The card's tabs show the same result in different ways. Which tabs show depends on the answer.

![Answer card with the Chart, Table, SQL, Ontology and Lineage tabs, here on the Table tab](../images/pulseiq/read-an-answer-1.webp)

## Steps

1. Ask a question about a data product. See [Ask a question in chat](ask-a-question.md).
2. Find the answer card. Its title is on the left and the tabs are on the right of the card header.
3. Select a tab to switch the view.

## The tabs

| Tab | What it shows |
|---|---|
| **KPI** | A single figure, when the answer is one number. |
| **Map** | Routes or places on a map, when the result has locations. Rates and shares colour the map. |
| **Chart** | The result as a chart. |
| **Table** | The rows of the result. |
| **SQL** | The query PulseIQ ran. |
| **Ontology** | The data product's ontology, with the entities this answer used highlighted, and the data product's tables (used or not used). See [Check what an answer is based on](check-what-an-answer-is-based-on.md). |
| **Lineage** | Where the tables the answer read come from. |
| **Data Quality** | Quality results for the data the answer read, when they are available. |

> **Note:** Chats saved before the **Ontology** tab existed may show it as **Context**; it is the same view.

## Answer graph

Some answers are traced through the data product's ontology. They show a card headed "Traced through the *product* ontology" with step cards and an **Answer graph**:

- Every node is a row the answer counted; every line is a real link between two of them.
- Select a step in the path above the graph to light up its rows.
- Select the expand button (**Bigger graph**) to enlarge it.
- Select **Open in ontology** to open the same graph in the ontology view. See [Ontology](../ontology/index.md).

## Related

- [Check what an answer is based on](check-what-an-answer-is-based-on.md)
- [Add an answer to a dashboard](add-an-answer-to-a-dashboard.md)
- [Rate an answer](rate-an-answer.md)
