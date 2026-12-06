---
title: "Ask questions on the Graph tab"
description: "Ask a question about an entity in plain language and see the answer, how it was traced, and the rows it counted drawn as a graph."
---

On an entity's **Graph** tab you can ask a question in plain language. valuepulse plans a path through the ontology, queries the data where it lives, and answers with a bottom line, the steps it traced, and an **Answer graph**: every node is a row the answer counted, and every line is a real link between two of them.

## Before you start

- You need the **View ontology** permission on the 360 product (part of every access level, including **Viewer**). Asking on the **Graph** tab doesn't need **Ask AI** or **Query data**.
- Answers are only as good as the joins. Check the relationships' join columns first. See [Edit entities and relationships](edit-entities-and-relationships.md).

## Ask a question

1. Open the ontology: **Products** › the 360 product's **⋯** menu › **Ontology**.
2. Click an entity, for example **Flight**, and open the **Graph** tab. It first shows a sample of the entity's records and their related records.
3. In the chat box ("Ask AI to get any items or build your graph..."), type a question, for example "Which airports had the most weather cancellations last week?", and click **Ask**.
4. While it works, the canvas shows "Building the answer graph" (planning the path, querying the data and linking the rows it finds).

![Graph tab with an answer graph of airports and flights, the path ribbon and the answer panel ranking airports by cancelled flights](../images/ontology/ask-questions-on-the-graph-1.webp)

## Read the answer

The answer panel shows:

- **Answer**: the bottom line, with KPI tiles where useful. A ranking shows as "Top … by …", as a **List** or, for places, a **Map**.
- **How we traced it**: each step of the path through the entities, with the rows it found.
- **What stands out**: notable points in the result.
- **Not in the data**: parts of the question the data can't answer.
- **Next**: a suggested next step and follow-up questions. Click a follow-up to ask it.
- **Show how this was answered**: where it **Ran on**, what it was **Ranked by**, and the SQL of each step. Click **Copy SQL** to reuse it in [Explorer](../data-products/query-data-in-explorer.md).

## Read the answer graph

- The ribbon above the canvas lists the path steps. Click a step to light up its rows; the rest fades.
- Hover a sentence in the answer to light up the rows it names.
- Click **Explore all** to go back to the full explore graph.
- Click **Hide the answer panel** or **Show the answer panel** to give the graph more room. Use **Full screen** for a large view.
- For an earlier answer in the chat, click **Show on graph** to draw it again.

> **Note:** An answer is cached briefly and refreshed when an action changes the data. Very old answers can't reopen their rows: "This answer is too old to reopen its rows. Ask the question again to see them."

## Adjust the explore graph

Open **Options** on the Graph tab to:

- Choose **Display properties**: the column used to label each entity's nodes.
- Set the **Limit of root nodes** and **Limit of branch nodes** shown.

## Open a PulseIQ answer in the ontology

When PulseIQ answers a question about a 360 product by tracing the ontology, the answer has an **Open in ontology** button. It opens the ontology on the answer's last entity, with the same answer graph on its **Graph** tab.

## Related

- [Explore the ontology graph](explore-the-ontology-graph.md)
- [PulseIQ overview](../pulseiq/index.md)
- [Ontology overview](index.md)
