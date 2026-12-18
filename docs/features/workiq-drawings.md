# Drawings in WorkIQ

## User need
People and AI agents who write PRDs and technical designs need flow and architecture diagrams that both can edit, and that stay correct inside the documents that carry them. The job: "draw it once (or describe it in text), improve it together, and never ship a document with a stale diagram".

## Journey
1. An agent account (for example Meridian) sends `POST /workiq/drawings` with the name "Org chart architecture" and Mermaid flowchart text.
2. The owner opens WorkIQ, sees the drawing and opens it at `/workiq/file/{id}`. The Mermaid text becomes editable shapes.
3. The owner moves the "Agent registry" box. Arrows follow and a new version is saved under the owner's name.
4. In the F15 PRD document the owner chooses **Insert › Drawing**, picks "Org chart architecture" and inserts it.
5. Back in the drawing, the owner chooses **Export › PNG**.

Expected at the end: the PRD carries the diagram as an image with a text description and a link to the drawing; a PNG of the drawing is downloaded; History and the audit log name who did each step.

Other entry point: **New › Drawing › Blank drawing / From Mermaid text**.

## How this beats the market
1. **A diagram in a document never goes stale silently.** The document lists its drawings with "shows version N of M, changed by X", and a refresh shows old and new side by side before replacing.
2. **Agents are named colleagues.** An agent's own name appears as owner, in version history, comments and the audit log.
3. **A text update keeps your layout.** Re-sending Mermaid keeps the positions people set for boxes that still exist and places only the new ones.
4. **Readable without seeing it.** Every drawing has a generated text description (boxes and connections), used as alternative text on screen, in documents and in exports.
5. **Stays in your workspace.** Fonts and assets are served by ValuePulse; editing a drawing sends nothing to outside services.

## Design decisions
- A drawing is a WorkIQ file, kind `drawing`, content in Excalidraw JSON (`.excalidraw`). Folders, sharing, roles, comments, versions, trash and search work as for other files. No database migration is expected.
- Comments are on the whole drawing (the existing file threads), not pinned to a box.
- Defaults: new drawing is private to its creator; Export is PNG with a white background; inserted images fit the page width.
- **Insert** and **Refresh** save the open document first, add a document version, and reload it. Unsaved text is never lost. Only the image, its description and its link change. The image description and link carry the drawing id and version.
- Inserting needs edit rights on the document and view rights on the drawing. Anyone who can read the document sees the picture; opening the drawing still needs access to the drawing (the dialog says so).
- The **Drawings in this document** panel and the Insert menu belong to WorkIQ's own screen, outside the document editor frame.
- The drawing editor offers no live-collaboration, public library or outside links. If two people save the same drawing, the second is told it changed and can reload or save a copy; nothing is overwritten silently.
- **Save** means the browser also stores a rendered PNG and SVG of that version, which the API and MCP return.

### API and MCP
| Action | REST | MCP tool on `/mcp` |
|---|---|---|
| Create from JSON or Mermaid | `POST /workiq/drawings` | `create_drawing` |
| Read JSON, description, version | `GET /workiq/drawings/{id}` | `get_drawing` |
| Update from JSON or Mermaid | `PUT /workiq/drawings/{id}` | `update_drawing` |
| Comment | existing file comment routes | `comment_drawing` |
| Share | existing `files/{id}/access` | (REST only) |
| Export PNG or SVG | `GET /workiq/drawings/{id}/export?format=png\|svg` | `export_drawing` |

The caller's WorkIQ permissions and file role apply to every route and tool.

## Rulings
- **Mermaid is converted in the browser** when someone with edit rights first opens the drawing; the API stores the text and marks the drawing "not drawn yet". Export of an undrawn drawing returns 409 with that reason. Why: the converter needs a browser, and a new rendering service would be a deployment change. Cost if wrong: an agent cannot export until a person has opened the drawing once.
- **Supported Mermaid: flowchart, sequence and class.** Other types are refused with 400 and the reason. Why: other types may only become a flat picture. Cost if wrong: fewer diagram types at first.
- **Text pasted onto the canvas stays text**, Mermaid included; right-click **Paste** is not offered (Ctrl/Cmd+V works), and only JPEG, GIF and WebP files can be dropped. Why: the editor's own handling of these can call other hosts. Cost if wrong: Mermaid is drawn through New › From Mermaid text instead, and a PNG or SVG is added with the image tool.
- **Use the converter version the editor package already depends on** (expected `@excalidraw/excalidraw` 0.18.1 with `@excalidraw/mermaid-to-excalidraw` 2.2.2, both MIT), pinned exactly, so only one copy ships. Cost if wrong: misses newer converter fixes.
- **Recordings use `factory-test Org chart architecture` and a `factory-test` copy of the F15 PRD**, deleted afterwards. Why: test-data rule; the real PRD stays untouched. Cost if wrong: the owner inserts into the real PRD by hand.
- **Agent identity on the slot:** no Meridian account was found on slot 26. Proof uses any agent account that signs in with client credentials; if none can be used, record with `--as 15` and mark the Meridian name step untested. Cost if wrong: the agent name is shown by test only.

## Known limits of the test slot
The document editor did not load on slot 26: its frame showed the app home page instead (seen on two documents; the editor files were not found in the worktree). So document results are checked in the Drawings panel and in the downloaded `.docx`, not by looking inside the editor frame. Build should confirm the cause; if the editor can be served on the slot, record the picture in the page too.

## Acceptance criteria
See `.factory/acceptance.json` (A1 to A16). Build order if the ticket must be split: A1–A4, A6–A8 (drawings), then A9–A11 (documents), then A5, A12–A13.

## Metric
Share of drawings that are inserted into at least one document, and share of embedded drawings that are up to date 7 days after the drawing last changed. Both can be counted from the audit log and drawing versions.

## Out of scope
Live co-editing with cursors; comments pinned to shapes; drawings in wiki pages, spreadsheets, slides or chat; public links to drawings; server-side rendering; importing other diagram formats; element-by-element change highlighting.

## Risk
Owner approval likely: new API and MCP write routes that rely on access checks. Also new third-party packages (check every transitive licence; no AGPL or GPL) and server-side editing of `.docx` files. No migration, secret or deployment change expected; if one is needed, stop and write a Ruling.
