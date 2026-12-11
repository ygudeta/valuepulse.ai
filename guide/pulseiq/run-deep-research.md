---
title: "Run deep research"
description: "Have PulseIQ plan several queries on a data product, cross-check them and write a cited report."
---

**Deep research** plans several queries, runs them, cross-checks the results and writes a cited report. It works on data products and takes a few minutes.

## Before you start

- Deep research is available in **Auto** mode or when you picked a data product. It is not available in **Enterprise** or **Web Search** mode.
- In Auto mode, deep research runs only when PulseIQ answers from a data product.

## Steps

1. Optional: pick a data product with `@` or the **+** menu. See [Ask about a specific data product](mention-a-data-product.md).
2. Select the **Deep research** button next to the composer so it shows as on. You can also turn it on in the **+** menu.
3. Ask a broad question, for example: *Why did on-time performance drop on our busiest routes this quarter?*
4. Wait. A research run usually takes two to three minutes. You can watch the reasoning steps while it works.

![Deep research report with key figures, the summary and how the answer runs through the data](../images/pulseiq/run-deep-research-1.webp)

## What the report contains

| Part | What it shows |
|---|---|
| Title and key figures | The answer in one line and the figures that matter most. |
| **How the answer runs through the data** | The question traced through the data product's ontology, with an **Answer graph**. See [Read an answer's tabs](read-an-answer.md#answer-graph). |
| Sections | Findings in bullets. Small numbers cite the research step each finding comes from. |
| Step cards | Numbered cards, one per research step (for example **1** *Most delayed routes*), each with **Chart**, **Table**, **SQL**, **Ontology** and **Lineage** tabs. |
| **Findings**, **Cross-checks**, **Caveats** | What PulseIQ concluded, which results agree (✅) or differ (⚠️), and the limits of the data. |
| **Evidence: N more steps** | Steps that support the report but aren't shown above. Select **Show evidence** to open them. |
| Follow-up buttons | Up to three next questions. |

## What happens next

- The **Deep research** switch stays on for your next questions in this chat. Select it again to turn it off.
- Turn the report into a deck with **Slides**, save it with **Save to WorkIQ**, or put its charts on a dashboard. See [Present an answer as slides](present-an-answer-as-slides.md) and [Add an answer to a dashboard](add-an-answer-to-a-dashboard.md).
- If the connection drops during a long run, PulseIQ keeps working and opens the report when it is ready.

## Related

- [Check what an answer is based on](check-what-an-answer-is-based-on.md)
- [Make a deck, report, workbook or PDF](make-a-file-in-work-mode.md)
