---
title: "Ask PulseIQ while you edit a file"
description: "Use the PulseIQ panel inside a WorkIQ editor to ask about the file, write or rewrite text, and add research from data products."
---

The **Ask PulseIQ** panel sits beside an open file. It can answer questions about the file, write into it, rewrite text you select, and research a data product or asset and write the results into the file.

## Before you start

- Your role needs the **WorkIQ AI Assist** permission. Without it, the **Ask PulseIQ** button doesn't appear.
- To let PulseIQ change the file you need **Editor** access. With less access you can still ask questions; changes are refused with "You need edit access to change this file."

## Open the panel

1. Open a file in WorkIQ.
2. Select **Ask PulseIQ** in the editor header. A new file opens with the panel already showing.
3. The panel is titled **PulseIQ** *about this file*.

You can also use the **PulseIQ** menu in the editor. It lists ready-made actions for the file type, for example:

| File type | Examples in the **PulseIQ** menu |
| --- | --- |
| Document | **Help me write**, **Refine the selected text**, **Summarize this document**, **Add a chart from a data product** |
| Spreadsheet | **Analyze data**, **Generate a formula**, **Generate a chart**, **Generate a pivot table**, **Load from a data product** |
| Presentation | **Beautify this slide**, **Help me visualize**, **Create a slide**, **Summarize this presentation** |

**Show the PulseIQ panel** and **Ask something else** are at the bottom of the menu.

[//]: # "screenshot: /workiq/file/:id — document with the Ask PulseIQ panel open, showing starter prompts"

## Ask or write

1. Pick a starter in the panel (for example **Summarize this document**, **Explain this spreadsheet** or **Summarize the slides**), or type in the **Ask PulseIQ** box and press Enter.
2. In a document you can also pick **Continue writing from my cursor** or **Write an executive summary here**. PulseIQ writes into the document as suggestions. Select **Accept** or **Reject** when it finishes.
3. Under an answer, use **Insert** to put it in the file, or **Copy**.

## Rewrite selected text

1. In a document, highlight some text.
2. The panel shows the selection with actions: **Rewrite**, **Shorter**, **Longer**, **More formal**, **Simpler**, **Fix grammar**, **Explain**.
3. Pick one. Review the result, then accept or reject it.

## Research a data product into the file

1. In the panel, select the **+** button (**Add product or asset**), then **Product › Add product** or **Product › Add asset**. Or type `@` in the box and start typing a name (data product, asset, BI report, KPI, table or file).
2. Pick a source, for example **US Airline Operations 360**. It appears as a chip above the box.
3. Ask a question, or select **Deep research on the added sources**.
4. PulseIQ researches the data and writes the report into the file. If the file is empty, it writes a data-rich report: KPI tiles, charts and a table from the query results, each with what it is based on.

The note under the box shows where answers come from: **Answers come from the added sources**, or **This file + company**, **This file + web**, or **This file, company + web**, depending on the switches you turn on in the **+** menu (**Enterprise**, **Web Search**). With neither on, PulseIQ uses **Auto**. The **+** menu also lists your **Connectors**.

> **Note:** PulseIQ can make mistakes. Check important figures. Everything PulseIQ writes is saved as a new version, so you can undo it with [version history](restore-a-version.md).

## Polish a file

Ask PulseIQ to "polish the design" (or pick **Polish the design** after it makes a file). For a document it restyles headings, tables, header and page numbers; for a spreadsheet it formats the sheet as a table; for a presentation it rebuilds the deck as a designed presentation.

## Use your voice

If voice is available, use the microphone button to dictate a question, or the voice chat button to talk to PulseIQ hands-free.

## What happens next

The sources PulseIQ used are recorded on the file. They show under **Built from** in the file's details. See [See a file's details, sources and storage location](view-file-details-and-lineage.md).

## Related

- [Ask PulseIQ about your files](ask-pulseiq-about-your-files.md)
- [Load data into a spreadsheet](load-data-into-a-sheet.md)
- [PulseIQ](../pulseiq/index.md)
