---
title: "About this guide"
description: "What ValuePulse is, how this user guide is organised, and how to read or publish it."
---

# ValuePulse user guide

ValuePulse is a workspace for trusted company data. Data teams connect sources and publish tables as **data
products** with business meaning, lineage, certification and access rules. Everyone else uses those products to ask
questions (**PulseIQ**), write documents and decks (**WorkIQ**), build dashboards (**PulseBI**), plan decisions
(**DecisionIQ**) and work together (**CollabIQ**).

Start at the [guide home](index.md), or jump straight to [Your first 30 minutes](get-started/first-30-minutes.md).

## How the guide is organised

The guide follows the [Diátaxis](https://diataxis.fr/) framework:

- **Get started** — an explanation of the product, a hands-on tutorial and the key concepts.
- **One section per module** — short how-to pages, one task each, with numbered steps. Most pages have
  *Before you start* (the permissions you need) and *What happens next*.
- **Reference** — the [Glossary](glossary.md) and [Troubleshooting and FAQ](troubleshooting.md).
- **DevOps** — installing, deploying and operating ValuePulse, in [devops/](devops/index.md).

| Section | Folder |
|---|---|
| Get started | [get-started/](get-started/what-is-valuepulse.md) |
| PulseIQ | [pulseiq/](pulseiq/index.md) |
| WorkIQ | [workiq/](workiq/index.md) |
| PulseBI | [pulsebi/](pulsebi/index.md) |
| CollabIQ | [collabiq/](collabiq/index.md) |
| DecisionIQ | [decisioniq/](decisioniq/index.md) |
| Data products & Explorer | [data-products/](data-products/index.md) |
| Ontology | [ontology/](ontology/index.md) |
| Admin | [admin/](admin/index.md) |
| DevOps | [devops/](devops/index.md) |

Examples follow Maya Chen, an operations analyst at the fictional airline Acme Air, and her colleagues Daniel Okafor,
Sofia Rossi and Liam Patel.

## Reading and publishing

- **On GitHub:** every page is plain Markdown. Links between pages are relative, so you can browse from here.
- **As a docs site:** the folder is a [Mintlify](https://mintlify.com/) project. `docs.json` holds the site name,
  theme, colours and navigation (tabs **Guide** and **DevOps**). To preview it locally, install the Mintlify CLI
  (`npm i -g mint`) and run `mint dev` in this folder.

## Conventions for writers

- Each page starts with YAML front matter (`title`, `description`); don't repeat the title as a heading.
- Labels in **bold** are copied from the app's English UI.
- `[//]: # "verify: …"` marks a step or label that still needs checking against the app.
- `[//]: # "screenshot: <route> — <what to capture>"` marks where a screenshot belongs. Don't add images by hand;
  generate them from these markers.
- Add every new page to `docs.json` so it shows in the site navigation.
