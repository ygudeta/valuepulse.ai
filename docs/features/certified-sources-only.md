# Certified-sources-only mode for PulseIQ answers

## User need
A decision-maker (or an admin on their behalf) who must defend a number in front of a board, auditor or customer needs PulseIQ to answer only from sources the business has certified: certified data products, certified glossary terms and certified metrics. If the certified sources can't answer, they want to be told so plainly, not given an answer built on a draft table or a metric the AI composed on the spot.

Job to be done: "Give me an answer I can defend, or tell me honestly that you can't."

## Terms
- **Certified data product**: a product whose certification status is `certified` and which is not archived (`ProductsController` lifecycle; `Certification.Status == "certified"`).
- **Certified glossary term**: a term from a product glossary whose current version carries a sign-off that is not stale (`GlossarySignOff`, `Certified.Stale != true`).
- **Certified metric**: a business metric whose source is a certified KPI (`BusinessSource == "certified KPI"`, today attached in `SessionManager.AttachCertifiedKpisAsync`).
- **Uncertified**: everything else, including drafts, archived products, stale glossary certifications, semantic-layer metrics ("semantic layer, not certified") and AI-composed metrics ("composed by AI").

## Behaviour
1. **Company default** (admin only): a setting "Certified sources only", with the values `Off` (default), `On`, and an extra choice "Let people choose" (per-chat toggle available). Off by default so nothing changes for existing companies.
2. **Per-chat toggle**: shown in the PulseIQ chat only when the company setting is `Let people choose`. When the company setting is `On`, the chat shows the mode as on and locked, with a short note "Set by your admin". When `Off`, no toggle appears.
3. **While the mode is on for a chat**, PulseIQ:
   - queries only certified data products the user can already access (existing access rules still apply; the mode only narrows, never widens);
   - uses only certified glossary terms and certified metrics for definitions and calculations;
   - never composes a new metric, and never uses a semantic-layer-only metric;
   - if the question cannot be answered from those sources, replies with a plain message: "I can't answer this from certified data." plus one line on why (for example "No certified data product covers customer churn") and, where known, the name of an uncertified product that may hold it, labelled "not certified, not used". It does not run any query on that product and does not guess a number.
4. **Reasoning shows the mode**: every answer produced with the mode on carries, in its Reasoning, a line "Certified sources only: on" and the list of certified items used (products, glossary terms, metrics, by name). For a refusal, Reasoning shows the mode on and that nothing was used.
5. **Mode off**: behaviour and Reasoning are unchanged from today.
6. **Mid-chat changes**: switching the toggle applies to the next question only; earlier answers keep the mode they were given under.
7. **Fail closed**: if certification status can't be determined for a source, treat it as uncertified.

## Journey
1. Admin opens company AI settings, sets "Certified sources only" to `Let people choose`, saves.
2. A user opens PulseIQ chat and turns on the "Certified sources only" toggle.
3. User asks a question only an uncertified product can answer (test data: a `factory-test` draft product).
4. PulseIQ replies "I can't answer this from certified data" with the reason. Reasoning shows "Certified sources only: on" and no sources used. No numbers appear.
5. User asks a question a certified product can answer.
6. PulseIQ answers; Reasoning shows "Certified sources only: on" and lists the certified product, glossary terms and metrics used.
7. User turns the toggle off and repeats step 3's question; PulseIQ answers as it does today.
8. Admin sets the company default to `On`; a user's new chat shows the mode on and locked.

Expected at the end: with the mode on, every answer is either from certified sources (listed) or a plain refusal; nothing falls back to uncertified data.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (items A1 to A10).

## Metric
- Share of answers under the mode whose Reasoning lists at least one certified source (target: 100% of non-refusal answers).
- Number of answers under the mode that used an uncertified source (target: 0).
- Number of "can't answer from certified data" replies, reported per week so owners of uncertified products can see demand and certify what matters.
- Count of companies and chats with the mode on.

## Out of scope
- Certifying anything on the user's behalf, or a "request certification" shortcut from the refusal message (possible follow-up).
- Changing how products, glossaries or metrics are certified.
- Dashboards, boards, Work documents and other surfaces; this ticket covers PulseIQ chat answers only.
- A per-department or per-user default; only company default plus per-chat toggle.
- Changing access control; the mode never grants access to anything.

## Risk
- A new company setting needs storage, which probably means a database migration: owner approval required, and builders may not edit existing migrations (add a new one).
- Touches a settings area (company AI settings): owner approval required.
- No auth, secrets, CI or deletes expected. The mode is read-only on data.
