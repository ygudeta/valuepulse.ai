# Ontology reasoning: computed properties and business rules that explain themselves

## User need
An ontology owner wants a definition such as "at risk customer" written once, in plain words, and used the same way by the Data tab, PulseIQ answers, filters and automations. Anyone can then ask "why is this one at risk?" and get the reason, based on what they are allowed to see.

## Journey
Diagram: `.factory/diagrams/user-flow.png`. Screens: `.factory/cuj/cuj.md`.
1. Owner opens an entity (e.g. Customer) in the ontology and chooses "Add computed property / rule".
2. Types: "at risk when no order in 90 days and more than 2 open complaints".
3. PulseIQ drafts a structured definition: name, result type, and conditions over the entity's properties and linked objects (aggregations such as count, latest, sum over a link, up to 3 hops). The owner edits any condition.
4. Save-time checks run: cycles between computed properties, type errors (e.g. comparing a date to a number), missing links or properties. Errors name the rule and the property in plain words and block the save.
5. The owner previews: number of matching objects out of the total, a few examples, and a "check against a direct query" that runs an independent count.
6. The owner saves. The definition is compiled to governed SQL (no free-form code, no user scripts).
7. The property shows as a column in the entity's Data tab, can be used as a filter, is available to PulseIQ answers, and can be chosen in automation conditions.
8. Anyone asks PulseIQ (or clicks "Why?" on a row): "why is Acme at risk?" The answer lists each condition, the object's actual values, whether each is true, and the path followed (Customer → Order, Customer → Complaint).
9. A viewer who cannot see an input (restricted property, linked object or row) sees neither that input's value nor a reason that leaks it; they see that part is hidden.

## How this beats the market
1. Plain sentence to an editable, checked, structured definition, compiled to governed SQL; no user code.
2. Count and example preview before saving, with a one-click check against a direct query.
3. "Why" for one record: every condition, the real values and the path, the same for people in the UI and for PulseIQ.
4. Cycles and type errors caught at save with a message naming the rule and property, instead of forbidding chained computed properties.
5. One definition drives Data tab, answers and live automation conditions, and the viewer's permissions apply to the explanation as well as to the value.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1 to A13). All are provable on local slot 1 with the sample databases, as owner and as user 13 (Bea Business).

## Metric
- Share of computed properties saved after a preview (target: most).
- Preview count equals direct-query count in 100% of check runs.
- "Why" answers per week, and the share of automations that use a computed property.
- Zero explanation responses that include a value the viewer cannot read (checked by test).

## Out of scope
Machine-learned scores; user-written scripts or code; writing computed values back to source systems; redesigning the Data tab or automation screens (only adding to them).

## Risk
Additive: new definitions stored per entity, so a migration that only adds tables is expected (can be approved by the migration check if it only creates tables). Touches masked read paths (Data tab, PulseIQ answers, automation evaluation), so security review applies and the owner approves. Compiled SQL must be built only from allow-listed operators and identifiers (no string-built SQL from user text).
