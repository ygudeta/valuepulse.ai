# Decisions log

## Open (need an owner before M2)

| # | Decision | Options | Recommendation |
|---|---|---|---|
| 1 | GPT-5 nano as a second, cheapest OpenAI model | Add / skip | Optional (+$15) |
| 2 | OpenAI rate limits | Check the key's tokens-per-minute for gpt-6-luna | Must cover concurrency 2 with 38K-token prompts |
| 3 | Composer bridge for research/PulseBI | Build the local OpenAI-compatible bridge on cursor-sdk / SQL tiers only | Build it in M1 (needed to run Composer inside ValuePulse agents) |
| 4 | Core size | 125 frozen questions ($20, decided) / scale up later | 125, stratified (~11 per DB), disjoint from the 15-question pilot |
| 5 | Evidence-on track in M3 | Keep / drop | Keep for the pilot; decide for M3 from pilot results |
| 6 | Spend caps | M2 $3, M3 $25, M5a $25, M5b $6 | As listed; also Anthropic, OpenAI and Cursor spend limits |
| 9 | BIRD licence | BIRD is CC BY-NC 4.0, academic use only; non-academic use needs the BIRD team's permission | **Owner emails bird.bench23@gmail.com before M2**, describing a vendor-run study with an open release; until then, offline work only |
| 8 | Engine for core SQL | SQLite (native) / local Postgres-MySQL-MSSQL-Oracle copies | SQLite for the official evaluator; engines as an extension |

## Made

- 2026-11-13: name **ContextLift Bench**; folder `research/contextlift-bench` in `ygudeta/valuepulse.ai`.
- 2026-11-13: pin BIRD dev `dev_20240627/dev.json` as the question source of truth.
- 2026-11-13: T3 (research) and T4 (PulseBI) are custom extensions, reported separately from BIRD EX.
- 2026-11-13 (owner): **no stronger reference model**; small models only, with comparable settings; GPT runs on **Azure OpenAI**.
- 2026-11-13: research answers are cross-graded (each model judges the other's, never its own) plus blinded human review, because a small judge grading itself is biased.
- 2026-11-13: Composer 2.5 joins the core study through the official Cursor SDK (owner's suggestion). Smoke test: correct SQL in 3.0 s, tools disabled, empty sandbox cwd, 3,441 billed input tokens for a ~70-token prompt. Max tokens, reasoning effort and temperature can't be set: results labelled "matched where possible".
- 2026-11-13 (owner): OpenAI runs through the **OpenAI API** (owner's key), not Azure; choose the cheapest model closest to Haiku 5.5 / Composer 2.5. Picked **gpt-6-luna**: $0.10 / $0.50 per 1M (official pricing page), the same as Haiku 5.5, and OpenAI's newest small tier. Smoke test: correct SQL in 2.1 s with reasoning_effort low and max_completion_tokens. GPT-5.4 mini dropped (7.5× the price).
- 2026-11-13 (owner): every tier cut by 75%: pilot 60→15, core SQL 500→125, deep research 25→6, PulseBI 15→4. Core estimate $50 ($63 with contingency). Research and PulseBI become exploratory case studies (no significance claims).
- 2026-11-13 (owner): open release of all testing (questions, outputs, scores). **Publish the exported ValuePulse context; keep ValuePulse's prompts, rules and product code private.** SQL tiers stay fully reproducible (public harness prompt); research/PulseBI records replace internal prompt text with a fingerprint. Release to a separate public repo, only with the owner's approval.
- 2026-11-13 (owner): T3/T4 tasks frozen (docs/tasks.md) with reference answers in gold/tasks/.
- 2026-11-13: BIRD's licence is CC BY-NC 4.0, academic use only (README at commit dec31ae), not CC BY-SA as the source protocol says. Paid runs and publication wait for the BIRD team's answer (open decision 9).
- 2026-11-13: Composer runs with `fast=false` pinned (Cursor's default is fast). The Cursor SDK has no max-token, effort or temperature settings (confirmed: only `fast` is exposed).
- 2026-11-13: the Composer bridge is a plain OpenAI-compatible text endpoint, because ValuePulse's OpenAI-compatible path sends one text prompt with no tool calling. Each call is capped, logged, and uses no tools and an empty sandbox.
- 2026-11-13: frozen splits (seed 20261113): smoke 11, pilot 15, final 125 (simple 76 / moderate 38 / challenging 11), final disjoint from the pilot.
- 2026-11-13 (owner): proceed with paid runs (smoke, pilot) before hearing from the BIRD team; publication still waits on decision 9.
- 2026-11-13: C3/C4 context = ValuePulse's semantic-model YAML per 360 product, exported exactly as its SQL generator builds it (question-independent), then converted to SQLite by a fixed policy (scripts/export_valuepulse.py: strip engine prefixes, resolve table IDs, sqlglot translation validated against SQLite). 86% of 1,797 expressions run on SQLite; the rest stay as ValuePulse wrote them (disclosed). ValuePulse's prompt and rules are not part of C3/C4. Known ValuePulse defect kept as-is: some generated fields quote column names with single quotes (string literals).
- 2026-11-13: M2 pilot done ($1.80 of $3): C1 best for Haiku/Luna, C3 best for Composer; see docs/pilot-results.md.
- 2026-11-13 (owner): fix the ValuePulse quoting defect. Root cause was ValuePulse's YAML builder (Sanitize swapped " for '), plus a table-ID lookup that dropped physical columns; fixed in ValuePulse with tests, and the SQL agent now repairs single-quoted/unquoted column names deterministically when a query fails. C3/C4 for M3 use the fixed export; pilot v1 context archived in contexts/valuepulse-v1/.
- 2026-11-14: first T3/T4 run inside ValuePulse invalidated (kept in runs/invalid-*). Restarting the backend abruptly on Nov 13 made Hangfire re-run semantic-analysis jobs for all 75 BIRD tables; the rebuild overwrote each view and dropped its data-driven joins (ValuePulse bug: a rebuild only re-derives FK joins). Fixed in ValuePulse (SemanticViewService keeps existing relationships on rebuild); all 238 joins restored from the Nov 13 export (RestoreLive) and verified by re-export. Caveat for the report: the rebuild also regenerated measures/dimensions, so T3/T4 run on views whose AI-written metrics differ from the C3/C4 SQL context; tables and joins are identical. ModelSwapLive now limits each task (20 min research, 30 min board) and records a timeout instead of hanging.
- 2026-11-14: re-test of value dictionaries on fresh split final2 (pre-registered): expectation not met (change itself 0.0 / −4.0 / +4.0; generic profile beats ValuePulse+values for all models). Harness fix during the run: reference (gold) SQL gets a 600 s limit and a gold failure no longer stops a run (question 518's gold takes 33 s). Next: lean SQL context (columns + values + joins).
- 2026-11-14: re-test 2 (final3, pre-registered): profile-informed rebuild +4.5 pooled (n.s., all models positive); profile-first −1.6 (not met); lean best (+2.9* over profile-first). ValuePulse default SQL-context layout set to Lean. Column profile + value dictionary run in the table pipeline after classification (permanent).
- 2026-11-14: re-test 3 (larger models, final3): Sonnet 5.5 and GPT-6.1 Sol do not close ValuePulse's gap to the generic profile (−4.8, −4.0); lean still beats classic; +2–11 points over small models for 16–20× cost per correct answer. Next lever: trim generated measures to those a question needs.
- 2026-11-14: re-test 4 (certified ValuePulse, small models, final3): +2.4* over AI-only lean, −2.4* vs generic profile. Next: certified meanings + profile + joins, measures on demand (lean-certified).
- 2026-11-14: re-test 5 (final4): certified lean+matched ≈ generic profile (−0.8) and +4.8* over AI-only; matched measures = same accuracy, ~43% cheaper. Research check: certified-KPI planner +0.29/10 (n.s.), fixes R1/R6. Shipped: per-task context (SQL lean + MeasureMatcher, dashboards classic), KPI certification flag, certified KPIs attached as business metrics, planner catalog fix (columns from ColumnsWithProfiles, value meanings, certified first). Simulated steward certifications removed after the test.
