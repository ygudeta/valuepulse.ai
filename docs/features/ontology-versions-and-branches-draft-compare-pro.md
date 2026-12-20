# Ontology versions and branches: draft, compare, propose, merge, restore

## User need
An ontology owner and a second editor want to change the business model (entities, relationships, actions, rules) without breaking the answers, MCP tools and automations that rely on the certified version, and to undo a change that turned out wrong. Today the ontology has a version number and a text history, and any edit removes certification.

## Terms
- **Certified version**: the live ontology. Questions (PulseIQ), MCP and automations read only this.
- **Branch**: a named working copy started from the certified version. One level only.
- **Proposal**: a branch submitted for review. **Merge**: the branch becomes the new certified version.
- **Version list**: every certified/merged version, newest first, each with Restore.

## Journey
Diagram: `.factory/diagrams/user-flow.png`. Screens: `.factory/cuj/cuj.md`.
1. Owner opens a certified ontology (Product > Ontology > Review). A new "Branch" button starts a named branch (e.g. "factory-test rename customer"). A banner says: "You are editing branch X. Questions, MCP and automations still use certified version N."
2. Owner edits entities, relationships, actions and rules on the branch. Certification of the live version is not touched.
3. Owner opens Compare. Added, changed and removed items appear side by side, each with a plain sentence ("Entity Customer renamed to Client; 2 relationships and 1 rule follow it").
4. Owner chooses "Propose for review", with a note. The branch becomes read-only while proposed.
5. A second person with manage rights opens the proposal, sees Compare and the impact list, and approves or comments (changes requested). The proposer cannot approve their own proposal.
6. If the certified version changed since the branch started, the merge screen lists only the conflicting items. For each the merger picks "Keep certified", "Use branch" or edits the text. Non-conflicting items are merged without a prompt.
7. Before merge, "Used by removed items" lists saved object sets, apps, automations and verified answers that use a removed or renamed item. The merger must tick "I have checked" for each before Merge is enabled.
8. Merge creates a new certified version N+1, recorded in history with who, when and the note. The branch closes.
9. Version list: each version has Restore. Restoring version K creates a new version N+2 with K's content (history is never rewritten), with a required reason.
Without a branch, editing, review and certify work exactly as today.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1-A16).

## How this beats the market
1. **Plain-words Compare.** Every sentence names the change and what follows it, for non-engineers; others show files, tasks or status flags.
2. **Impact check before merge** covering saved object sets, apps, automations and verified answers, with an acknowledgement step; others check only models or dashboards.
3. **Live use is protected and says so.** Questions, MCP and automations stay on the certified version for the whole branch, shown on screen.
4. **Conflicts only for what conflicts.** Per-item choice (certified, branch, edit); clean items never block.
5. **Restore as a new version**, with who and why in the same history; merged work is never terminal.

## Metric
Share of ontology changes made via a branch rather than direct edit; number of times live answers show an uncertified model (target 0); restores used; merges where the impact list was non-empty and acknowledged.

## Out of scope
Branching data (only the ontology definition); more than one level of branches (no branch from a branch); automatic merge of conflicting items; changing existing edit and certify behaviour without a branch.

## Risk
Additive storage only: new branch/proposal/version records stored alongside the ontology; existing ontology documents stay readable and unchanged (missing new fields read as defaults; no change to existing columns). If a new table is needed it must pass `tools/migration-check.py` (additive); anything else needs the owner. Touches access: approving needs manage rights and author is not approver (permission check, owner approval expected for this PR). No deletes of existing data.
