# Ruling W8: drawing packages are needed (owner decides)

**What:** The factory guard refused the package install ("no dependency changes on this ticket"). Nothing was added.
The server side of drawings was built; the drawing editor was not.

**Why it matters:** The ticket and spec require Excalidraw. Without these packages there is no editor, no Mermaid to
shapes conversion and no PNG/SVG rendering, so the main journey cannot be completed.

**Needed (exact pins, in `frontend/`):** `@excalidraw/excalidraw@0.18.1`, `@excalidraw/mermaid-to-excalidraw@2.2.2`,
`react@18.3.1`, `react-dom@18.3.1` (the app is Mithril; Excalidraw is a React component).
Licences of the transitive packages are NOT checked yet (A16).

**Decision for the owner:** allow these four for W8 and run a second build round, or drop/re-scope the editor.

**Cost if wrong:** merged on its own, this branch adds drawings that people can see, share and comment on by API,
but cannot open or edit in WorkIQ. Recommendation: do not merge until the editor is built.
