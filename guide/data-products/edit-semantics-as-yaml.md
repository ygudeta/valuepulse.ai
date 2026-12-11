---
title: "Edit semantics as YAML"
description: "View, download, edit, validate and certify a product's or table's semantics as an Apache Ossie YAML document, with PulseIQ as co-author."
---

The **Semantics** tab shows a product's measures, dimensions and relationships as a table. The same semantics are
also available as one YAML document in the **Apache Ossie** format, an open standard for semantic
models that is incubating at the Apache Software Foundation. Use the YAML view to review the whole model at once,
copy it to another tool, or change many definitions in one go.

Edits go into a **draft**. PulseIQ and the **Semantics** tab keep using the live semantics until someone certifies the
draft.

## Before you start

- Anyone who can open the product's **Semantics** tab can view and download the YAML.
- To edit, save or discard a draft, and to use **Ask PulseIQ**, you need the **Edit product** permission on the
  product (part of the **Editor** and **Steward** access levels).
- To certify a draft you need the **Certify** permission on the product (part of the **Steward** access level).
- For a single table (in Explorer or a connection's repository), you need permission to edit the table's details to
  edit and certify.

## Open the YAML view

1. Click **Products** in the top bar and open the product, for example *Airline 360*.
2. Open the **Semantics** tab.
3. In the **View · YAML** switch at the top, click **YAML**.

For one table, open the table's options menu in Explorer's **Schema** panel, choose **Semantics**, then click **YAML**.
See [Browse and profile tables](browse-and-profile-tables.md).

The status line above the document shows:

- **Live · certified by** a person **on** a date, or **Live · not certified yet**.
- **Draft by** a person **· updated** a date and time, when a draft exists.
- The Ossie spec version, for example **Ossie 0.3.0.dev0**.
- **Some tables have no semantics yet:** followed by their names, when part of the product isn't modelled.

![Semantics tab in YAML mode with the status line and the read-only document](../images/data-products/edit-semantics-as-yaml-1.webp)

## Download the document

Click **Download .ossie.yaml**. The file is named after the product, for example `airline-360.ossie.yaml`. If you are
editing, the download contains the text in the editor, including unsaved changes.

The document holds one dataset per table, with its fields, metrics and relationships. valuepulse-specific details are
kept in a `VALUEPULSE` extension block. Extensions written by other vendors' tools are preserved as they are, so you
can round-trip a file through another Ossie tool without losing its settings.

## Edit the semantics

1. Click **Edit**. The editor opens the existing draft, or the live semantics when there is no draft yet. A badge
   shows **Editing the draft** or **Editing (no draft yet)**.
2. Change the YAML. valuepulse checks the document as you type (**Checking…**) and lists the result under the editor:
   - **No issues: this is a valid Ossie model.**
   - Or a count such as **2 errors · 1 warnings**, with each issue's line, message and path. Click an issue to jump to
     its line. Problem lines are also underlined in the editor.
3. To replace the document with a file, click the upload icon (**Upload YAML**) and pick a `.yaml`, `.yml` or `.json`
   file. To use text you copied, click the clipboard icon (**Paste YAML**). Both are undoable edits (Ctrl+Z or
   Cmd+Z).
4. Click **Save draft**. You see "Draft saved. The live semantics stay as they are until you certify." A draft with
   errors isn't saved: the errors are listed so you can fix them.
5. Click **Done** to leave the editor. If you have **Unsaved changes**, you are asked "Leave without saving your
   changes?".

To throw a draft away, click the bin icon (**Discard draft**) and confirm "Discard the draft? The live semantics stay
as they are."

![Semantics YAML editor with a YAML syntax error listed under it](../images/data-products/edit-semantics-as-yaml-2.webp)

## Certify the draft

Certifying replaces the live semantics with the draft. From then on PulseIQ and the **Semantics** tab use it.

1. While editing, fix every error. **Certify** is disabled while the document has errors ("The document has errors;
   fix them before certifying.").
2. Click **Certify** and confirm "Certify this draft? It replaces the live semantics that PulseIQ and the Semantics tab
   use." Unsaved changes are saved to the draft first.
3. You see "Certified. PulseIQ now uses these semantics." The status line changes to **Live · certified by** you.

If the live semantics changed after the draft was saved, for example because the product was rebuilt or someone else
certified another draft, the status line warns "The live semantics changed after this draft was saved. Review it
before certifying." When you certify, valuepulse names the tables that changed and asks "Certify anyway and replace
them?". Choose **OK** only if the draft should overwrite those changes; otherwise cancel, review the draft and certify
again.

## Ask PulseIQ to change the model

PulseIQ can act as a co-author for the semantic model. It changes the YAML as you ask, and you review every change as a
diff before it goes into the editor.

1. Click **Ask PulseIQ**. The **PulseIQ · Semantics** panel opens on the right (and the YAML view, if it isn't open yet).
2. Pick a suggestion, or type (or dictate) your own request in **Ask for a change to the semantic model…** and press Enter:

   | Starter | What PulseIQ does |
   |---|---|
   | **Describe every field** | Writes a one-sentence business description for fields and metrics that have none, keeping specific ones. |
   | **Add an on-time rate metric** | Adds a metric for the share of on-time rows, using the real delay column. |
   | **Add synonyms business users say** | Adds 2–4 synonyms to important fields and metrics, keeping existing ones. |
   | **Check the relationships** | Checks that every relationship points at real datasets and columns with the right cardinality, fixes mistakes and adds clearly missing ones. |
   | **Mark time fields** | Marks date and time fields as time dimensions and sets their data type. |

   To change only part of the model, select those lines in the editor before you ask. **Only the selected lines** shows above the box; click it to ask about the whole model instead.
3. Read the **Proposed change**: a summary and a side-by-side diff of the current text and PulseIQ's version. You can
   adjust the right-hand side before accepting. If the proposal still has errors, you see how many.
4. Click **Accept** to put the change into the editor, or **Reject** to drop it.
5. Click **Save draft**, and certify when the model is ready.

Nothing PulseIQ proposes is saved until you save the draft. For example, Maya Chen asks "Add a metric for average
departure delay in minutes on the flights dataset", accepts the diff, saves the draft and asks Sofia Rossi, a steward,
to certify it.

## The PulseIQ panel

[//]: # "Same text on every page that has an Ask PulseIQ panel: wiki, files, semantics YAML, Explorer"

Every editor has the same **Ask PulseIQ** button in its toolbar. It opens the PulseIQ panel on the right, titled **PulseIQ · *what you're editing*** (for example **PulseIQ · Co-author** or **PulseIQ · SQL**). The button stays highlighted while the panel is open; click it again, click **✕** or press **Esc** to close the panel.

- **Suggestions** show while you haven't asked anything yet. Click one to run it.
- Your requests are listed in the panel with a spinner while PulseIQ works, then a tick and a short summary, or the reason it didn't work.
- **Type** in the box at the bottom. **Enter** sends, **Shift+Enter** starts a new line.
- **Only the selected …** appears above the box while something is selected in the editor. Leave it on to change just the selection; click it to turn it off and ask about the whole thing.
- **Speak** instead of typing: click the microphone, talk, then click it again (or **✓**). Your words appear in the box so you can fix them before you send. The first time, your browser asks to use the microphone. Voice works in current Chrome, Edge and Safari, and in Firefox when your company has speech-to-text turned on for PulseIQ.
- **@** opens one list with two groups. **Data** lists the 360 and asset data products you can find; picking one adds it to the request so PulseIQ uses its data. **People** lists colleagues and teams; picking one writes **@Name** into your request, so PulseIQ can name them in what it writes. Use **↑**/**↓** to move, **Enter** or **Tab** to pick, **Esc** to close the list.

> **Note:** An @mention of a person in what PulseIQ writes is plain text. It doesn't notify the person. To notify someone about a file, add a comment that mentions them.

When the window is narrow, the panel floats over the right edge of the editor instead of squeezing it.

## What happens next

- Until the draft is certified, PulseIQ answers, dashboards and the table view keep using the live semantics.
- After certifying, the **View** table shows the new measures, dimensions and relationships.

## Related

- [Key concepts: Semantics](../get-started/key-concepts.md#semantics)
- [Add glossary terms and KPIs](add-glossary-terms-and-kpis.md)
- [Certify a data product](certify-a-data-product.md)
