# App builder on the ontology: operational screens without code (A32)

## User need
A product owner who builds, and team members who use. A team should get a working app (a queue, a detail view, buttons) on its own objects in minutes, without code. No app builder exists in the product today. Needs the Object explorer (A15) for its table and filter pieces.

## Journey
Full steps with screens and the user flow: `.factory/cuj/cuj.md`.
1. In a data product with a certified ontology open **Apps**, then **New**.
2. Start from a suggested layout for an object type, or **Describe your app** (the proposed blocks are shown as a list to accept or edit; nothing is saved until the person confirms).
3. Arrange blocks in a fixed single-flow layout: object table with filters, detail panel for the selected row, metric tiles, chart, action button (an existing ontology action), text.
4. **Preview** (optionally **View as** another person), then **Publish**. The published app opens at its own route.
5. **Share** with people who can already read the product.
6. Editing later changes only the draft; the published copy stays as it was until the next Publish. An earlier published version can be restored.
7. A viewer opens the app: every block reads through the ontology read path as that viewer (masked and hidden values stay so); action buttons run the existing action with its permission and approval flow and appear in the audit log and action history.
8. On small screens the blocks are one column.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (checked on app slot 1 with a factory-test app, owner and `--as 13`).

## How this beats the market
1. **View as** preview: the builder previews the app as any colleague and sees masked values and refused actions before publishing.
2. **Reviewable AI draft**: "Describe your app" proposes only known block types and existing actions, shown as a list to accept before anything is saved.
3. **Apps never widen access**: every block and action runs as the viewer, approvals kept; sharing is limited to people who can read the product; no public links.
4. **Draft and published are separate, with restore** of an earlier published version.
5. **One trail for people and agents**: the app's action history shows whether a person or an AI agent acted.

## Metric
Median time from "New app" to first publish; share of published apps with at least one action run by someone other than the builder in 14 days; count of refused or masked reads (shows access holding). Counted from audit events, no personal data.

## Out of scope
Custom code; public links; new action types; free-form positioning; changing the ontology or action definitions; apps spanning several products.

## Design decisions (rulings, owner can change)
- Ruling: an app stores a layout (block types, object type, property and action ids, filters), never row values · avoids copying masked data · cost if wrong: layouts referencing a later-hidden property show a notice and drop that block part for the viewer.
- Ruling: app share list is a subset of people who can read the product; losing product read removes app access automatically · never widen access · cost if wrong: small list-sync logic.
- Ruling: publishing needs product edit rights; running needs product read plus the action's own permission · reuses existing permissions · cost if wrong: owner can tighten.
- Ruling: restore keeps the last 10 published versions · bounded storage · cost if wrong: a constant.
- Ruling: AI draft may only name properties and actions visible to the person describing it · prevents leaking hidden names through a draft.

## Risk
- **Migration (additive)**: new tables for apps, app versions and shares; no change to existing tables (qualifies for `tools/migration-check.py`).
- **Reads masked data**: security review applies; all block reads reuse the explorer's visibility checks.
- **Actions**: reuse the existing run, approval and audit path unchanged. No change to auth, settings, CI or deployment.
