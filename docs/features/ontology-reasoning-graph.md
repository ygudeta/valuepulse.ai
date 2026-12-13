# Governance reasoning over a standards graph

## User need
A data owner or admin is about to treat a column as personal data and needs to know which dashboards, reports and
certified KPIs that affects, and why, without seeing anything they are not allowed to see. Developers need the same
answers through standard SPARQL.

## Journey
1. Set up: run the graph sidecar setup script, then the demo seed (below). Open `/products/295` (US Airline Operations 360).
2. Open the asset **Airline Passenger Bookings (demo)**, then its table. In **Columns**, edit `passport_number`, tick
   **Personal data**, choose **Save**.
3. In PulseIQ ask: "Which reports are affected if passport_number is reclassified as personal data?"
4. The answer lists the affected dashboards and reports. Each has the chain column -> table -> product -> dashboard or
   report, every link marked **stated** or **inferred**, and the rule that produced each inferred fact.
5. Ask: "Which certified KPIs use a definition that changed upstream?" after changing the demo boarding-time definition.
6. Sign in as Bea (`--as 13`) and ask question 3: only what Bea may access.

Expected: the owner sees 2 dashboards and 1 report; Bea sees 1 dashboard and 1 report and no trace of the third.

The question in step 3 also works before step 2: it then answers "what would be affected", labelled as a
what-if, and changes nothing.

## What gets built

### 1. Graph sidecar
- Oxigraph at a pinned version, run locally in the same way as the optimisation sidecar, bound to localhost only, with
  setup, start and stop scripts. The setup script verifies the download's checksum.
- Licence check recorded in the repository: MIT or Apache-2.0; no AGPL or GPL component. The check is done by Build.
- The address defaults in code and can be overridden by environment variable. No settings file has to change.
- ValuePulse works normally when the sidecar was never installed (it is optional).

### 2. Sync
- One named graph per product, so access can be enforced by choosing graphs.
- Synced: certified product ontologies; data products, tables, columns, classifications (including Personal data),
  glossary terms, KPIs, owners, policies, and lineage edges to dashboards and reports. A **dashboard** is a PulseBI
  dashboard; a **report** is a WorkIQ document or workbook with recorded lineage.
- **Metadata only.** No row values, sample values or classification evidence text goes into the graph.
- Incremental: a saved change is in the graph within 60 seconds. A full rebuild is available to admins and runs at
  sidecar start. Deleted items are removed, with the facts inferred from them.
- Each sync records time, duration, counts and anything skipped (with the reason).

### 3. Reasoning
- A built-in forward-chaining rule engine over the graph (see Ruling 1) covers subclass hierarchies, property chains
  (column -> table -> product -> dashboard or report) and classification rules, each declared once with an id and a
  plain-language sentence.
  - R1: a report or dashboard that uses a column marked as personal data is sensitive.
  - R2: a certified KPI whose definition, or a term it rests on, changed after certification needs review.
- Inferred facts are kept apart from stated ones and carry the rule id and the facts they came from. When a source fact
  goes away, so does the inference.
- Inferences are computed so that no inferred fact in one product's graph depends on facts from a product the reader
  cannot access.

### 4. Existing endpoints
- `POST /products/{id}/ontology/sparql`: full SPARQL 1.1 queries on the sidecar when it is up; today's in-memory
  behaviour when it is down. Same request and response shape; a response header `X-Graph-Source: sidecar|memory`
  says which ran.
- `POST /products/{id}/ontology/reason`: uses the rule engine when up, today's reasoner when down. Same response shape.
- Safety: read-only (SPARQL Update refused); `SERVICE` refused; `FROM`, `FROM NAMED` and `GRAPH` can only reach graphs
  the caller may read; a time limit and a row limit apply, and a cut result says so.

### 5. PulseIQ
- The two question types (reclassification impact; certified KPIs with changed definitions) are answered from fixed,
  parameterised graph queries. The model recognises the question and words the answer; it does not invent links.
- The chain is shown as an evidence graph with the rule, like today's investigations, and as a text list that a screen
  reader can read. Stated and inferred differ by label, not by colour alone.
- Every answer shows: graph synced at (time), reasoner used, anything skipped.
- Sidecar down or not synced: PulseIQ says the graph is unavailable and gives no partial list presented as complete.
- A column name that matches several columns the person may access: the answer lists them separately by table.

### 6. Who sees what
- A person gets graph results only for products they may access, and dashboards or reports only if they may open them.
  This applies to every link in a chain, to counts, and to the what-if.
- Hidden things are never named or counted. Every graph answer, for every person, carries the same line: "Results cover
  only the data you may access." It therefore reveals nothing about whether something was hidden (Ruling 2).

### 7. Personal data marker
There is no such marker today (columns have a class, a sensitivity and regulations). Add a **Personal data** checkbox
to the column editor, stored with the classification, audited like other classification changes, and kept on re-sync
when a person set it.

### 8. Demo seed
A script that adds, and with `--remove` deletes, synthetic **metadata** on the local slot: the table
`Airline Passenger Bookings (demo)` (`passport_number`, `boarded_at`, `flight_id`) in product 295; the dashboard
`Passenger Operations (demo)` and report `Monthly Boarding (demo)`; the product `Border Watchlist (demo)`, with no access
for user 13, sharing that table and owning the dashboard `Watchlist Review (demo)`; a certified KPI `On-time boarding
rate` resting on a boarding-time definition; and certification of the 295 ontology. The slot has no
`passport_number` column today.

### 9. Measurement
`build.json` reports full sync time, incremental sync time and the median and slowest of 10 runs of both questions, for
product 295 and the Airline 360 products (122, 214, 238), with triple counts.

## How this beats the market
1. Every impact answer is a readable chain from column to report that names the rule at each inferred step.
2. Each link says whether someone stated it or a rule inferred it.
3. Access applies to the whole inferred chain and its counts, not only to the final rows.
4. Answers say when the graph was synced and what was skipped, and never pass off a partial result as complete.
5. A changed definition is traced to the certified KPIs that rest on it, with their owners.

## Acceptance criteria
See `.factory/acceptance.json` (A1-A13).

## Metric
Share of impact and definition-change questions answered with a complete chain (not "unavailable" and nothing
skipped). Targets to check on the demo, not to gate on: a change visible within 60 seconds; a question answered by the
graph in under 2 seconds.

## Out of scope
- Approving or applying a reclassification from inside the answer; a preview panel in the column editor.
- Full OWL EL (for example existential restrictions); unsupported axioms are listed as skipped.
- Row values in the graph; row-level filtering of data (the graph holds metadata only).
- Re-certify or dismiss actions on affected KPIs; notifications.
- A user-written rule editor; SPARQL Update; federation; clustering the sidecar.

## Rulings
1. Rule engine over the graph instead of a Java reasoner · the needed rules are expressible as graph queries, with no
   second runtime and direct rule-by-rule explanation · cost if wrong: axioms beyond these rules are not reasoned; a
   reasoner can be added behind the same interface.
2. One constant "data you may access" line instead of "some results are hidden" · the latter discloses that something
   exists · cost if wrong: a person may not realise they should ask for more access.
3. A new Personal data checkbox rather than reading regulations or sensitivity as "personal" · "restricted" is not the
   same as personal · cost if wrong: owners must tick columns already tagged with a privacy regulation.
4. Synthetic metadata seed for the demo · no passenger data exists on the slot · cost if wrong: the journey does not
   show warehouse-profiled data.

## Risk
Needs owner approval: access enforcement (graph selection, endpoint and PulseIQ filtering) and a new downloaded
third-party binary. Also touches classification storage (new field, no database migration expected). Not to be changed:
settings files, CI, existing tests.
