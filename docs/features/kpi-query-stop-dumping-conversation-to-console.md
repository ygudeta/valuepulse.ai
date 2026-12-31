# KPI card run no longer writes the whole answer to the server console (S12311)

## User need
Anyone who opens or refreshes a KPI card in PulseIQ or on a dashboard trusts that their warehouse data is shown to them and nobody else. Today every run also prints the full answer (text, table rows, chart data read from the warehouse) to the backend's standard output, where process logs have no access control or retention rule. The people who own that data, and the on-call engineer who reads those logs, need the answer to stay out of them. The card the user sees must not change.

## Journey (reproduces the bug)
1. Sign in to a local app slot and open a product built on a local sample database (e.g. Formula 1 board /bi/2868822; Databricks products are not usable now, a 403 there is an environment problem).
2. In PulseIQ, ask for a KPI card (e.g. total of a numeric column as a KPI) or open a dashboard KPI card, so that `AgentHub.ExecuteKpiQuery` runs.
3. Look at the card: it shows the value, title and answer text.
4. Look at the slot's backend console (stdout).
5. Today (bug): the console holds a line starting `Conversation{...}` with the full serialised answer, including the value and rows shown on the card.
6. After the fix: the card is identical, and the console has no line containing the answer, rows or chart data.

## Behaviour after the fix
- `AgentHub.ExecuteKpiQuery` (backend/ValuePulse.Backend/Hubs/AgentHub.cs, the `Console.WriteLine("Conversation" + JsonSerializer.Serialize(...))` line, about 486) is removed. Smallest fix: delete the line.
- If a trace is wanted, only `_logger.LogDebug` with the chunk count, with no answer text, rows or values. No serialisation of the result.
- The returned `Conversation`, history update, session finalisation, guards, certified-only refusal and progress messages are unchanged.
- The commented-out copy of the method (about line 939) is dead code and may stay; it is not touched.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 Test first (fails on main): in backend/ValuePulse.Backend.IntegrationTests, call `ExecuteKpiQuery` with a test KPI whose result has a distinctive marker value (name it `factory-test-marker-...`), capturing `Console.Out`, `Console.Error` and a test logger; assert the marker is in none of them.
- A2 The same test still sees the marker in the returned `Conversation` (the answer is unchanged), so A1 cannot pass by an empty result.
- A3 No `Console.Write*` call that serialises a Conversation remains in the live `ExecuteKpiQuery` code.
- A4 UI: a KPI card in PulseIQ on a local sample product renders the same value, title and answer text before and after (recordings).
- A5 Console check, noted in build.json: the slot's backend log has no `Conversation{` line after running the card, before the fix it does.
- A6 Nearby behaviour intact: the certified-only refusal and a non-read-only SQL refusal for `ExecuteKpiQuery` still return their plain refusals; existing hub tests and the backend build pass unchanged.

## Metric
Count of lines on the backend console containing a serialised Conversation per KPI run: from 1 to 0.

## Out of scope
- Other `Console.Write*` calls elsewhere in the backend and the commented-out copy.
- Changing what the KPI card shows, the fast lane, lineage or history logic.
- Any UI change.

## Risk
Low, no auth, access, secrets, settings, migrations, CI or deletes. It lowers data exposure. Backend-only: one deleted line in AgentHub.cs plus one test file.
