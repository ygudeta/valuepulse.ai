# ContextLift Bench: plan

Prepared Nov 13, 2026. Implements [docs/source-protocol.md](docs/source-protocol.md). Plan only: nothing has been run.

## 1. Questions we answer

1. On identical tasks, how do Haiku 5.5, an OpenAI small model and Cursor Composer differ in **accuracy, latency and cost**?
2. Does **ValuePulse context** improve accuracy over schema-only, BIRD's own descriptions, and a generic enrichment baseline?
3. Does the gain hold when context size is **matched** (ValuePulse context is ~14× larger today, see §5)?
4. How much gain remains **without BIRD's question-specific evidence** (the realistic enterprise case)?
5. Can economical models complete **deep research** and **PulseBI builds** reliably?
6. For a target quality and latency, **which model + context is cheapest**?

ValuePulse is a hypothesis to test, not a presumed winner. A negative result is a valid result.

## 2. Task tiers (two separate difficulty axes)

| Tier | What | Gold / acceptance | Size (final) |
|---|---|---|---|
| T1 Simple SQL | BIRD `simple` questions | Official BIRD execution accuracy (EX) | part of a 500-question frozen set |
| T2 Medium/hard SQL | BIRD `moderate` + `challenging` | Official EX | part of the same set |
| T3 Deep research | 25 multi-part questions on BIRD DBs (incl. unanswerable ones) | Claim/evidence spec: required facts, numeric checks, citations, required abstentions; blinded human + validated LLM judge | 25 cases |
| T4 PulseBI build | 15 dashboard specs on BIRD DBs | Acceptance gates: valid board, correct metric/aggregation/filters, values match a reference query, usable visual; screenshot review | 15 specs |

BIRD difficulty labels stay as distributed. T3/T4 are **custom ValuePulse extensions**, reported separately and never
blended into BIRD scores.

## 3. Models and access

| Model | Access path | Notes |
|---|---|---|
| Claude Haiku 5.5 | Anthropic API (direct) | Adaptive thinking on by default: record effort, count thinking in output tokens |
| OpenAI small (GPT-5.4 mini or nano, or newer) | OpenAI API (direct) | **Needs an OpenAI API key.** Exact ID chosen after a live model-list + price check |
| Cursor Composer 2.5 | No documented model API | Cursor's key covers the Cloud Agents API only. Per protocol §4: **separate system-level exploratory track** (Cursor agent runs the same prompt), reported apart from the core table; never compare subscription fees to token prices. Unofficial OpenAI-style proxies are excluded from the core study |
| Claude Sonnet 5.5 (reference) | Anthropic API | Estimates the remaining quality gap |

ValuePulse already routes any AI component to any provider (AI Models page), so T3/T4 run the **real** ValuePulse
agents with the model swapped per run. No separate agent is rebuilt.

## 4. Data and leakage policy

- Pin BIRD dev release **dev_20240627** (local, `dev.json` sha256 `630272f2b1c44d8c…`). 1,534 questions, 11 databases.
  `question_catalog.csv` (split label `dev_20251106`) is a locally generated catalog of the same 1,534 questions, so we
  pin `dev.json` as the source of truth.
- Official evaluator and licence files are **not** in the local copy: fetch from the BIRD GitHub at a pinned commit and
  record checksums.
- Frozen splits, saved with seed and selection code:
  - **smoke**: 11 questions (1 per DB)
  - **pilot/tuning**: 60 questions, stratified by DB × difficulty
  - **final**: 500 questions, disjoint from the pilot, natural difficulty proportions (or reweighted, disclosed)
- Gold SQL and gold results live in an evaluator-only folder. They never enter prompts, context builders, caches or repair feedback.
- Model-generated SQL runs only against read-only snapshots, with time, row and memory limits.
- Contamination risk (public BIRD in training data) is disclosed.

## 5. Context arms

| Arm | Context | Measured size (avg tokens per SQL call) |
|---|---|---|
| C0 | Schema / DDL only | ~920 schema (+ ~600 instructions) ≈ 1.5K |
| C1 | C0 + BIRD's released table/column descriptions | ≈ 3.3K |
| C2 | C1 + generic automated profiling (sample values, ranges, null rates) | ≈ 8K (assumed until built) |
| C3 | C1 + ValuePulse-generated context (semantic views, classifications, KPIs, ontology, relationships) | ≈ 38K (measured from today's PulseIQ SQL calls) |
| C4 | ValuePulse context alone (no BIRD descriptions), from the same allowed sources | ≈ 38K |

Two views:
- **Natural:** each arm as produced.
- **Budget-matched:** C3/C4 trimmed to the C1 character budget by a fixed policy. This separates context *quality* from context *volume* (38K vs 3.3K tokens is the obvious confound).

Evidence: **evidence-off is primary**; evidence-on is a separate track with identical evidence for every arm and model.

The ValuePulse context is exported as a static snapshot per database for reproducibility.

## 6. Metrics

| | SQL (T1/T2) | Research (T3) | PulseBI (T4) |
|---|---|---|---|
| Quality | Official BIRD EX; failures by type (syntax, execution, wrong result, timeout, refusal, provider error) | Factual and numeric correctness, citation support, coverage, unsupported-claim rate, correct abstention | Each acceptance gate + all-up success |
| Latency | Request start → first token → completion; median, p90 | Total task time + per-step | Total build time |
| Cost | Input, output, cached and reasoning tokens × dated price; **cost per successful task** (failures and retries included) | Same + judge cost (separate ledger) | Same |

Also: per-database and per-difficulty breakdowns, micro and macro accuracy, and an error taxonomy (schema linking, joins,
aggregation, filters/values, dates, NULLs, ordering/limits, business semantics, tool misuse, hallucination).

Analysis: paired comparisons within each model (C3 vs C1, C3 vs C2, C4 vs C1, evidence on vs off), percentage-point
deltas with 95% bootstrap CIs clustered by database, McNemar as a supplement, and Pareto plots of cost vs quality and latency vs quality.

## 7. Milestones and gates

| | Deliverable | Gate | Spend cap |
|---|---|---|---|
| **M0 Inventory** | `docs/inventory.md`: counts, checksums, evaluator, licences | Verified local artifacts | $0 |
| **M1 Offline harness** | `vpbench` CLI (Python, uv): loader, frozen splits, gold isolation, context adapters C0–C4, provider interface + mock, logging, cost cap, resume, evaluator | Smoke run with the **mock** provider, no API keys, no gold leakage | $0 |
| **M2 Paid pilot** | 60 Q × C0/C1/C3 × 3 repeats × models | Results reconciled with logs; variance measured | **$40** |
| **M3 Core SQL study** | 500 Q × C0–C4 × evidence on/off | Pre-registered; complete logs; no selective reruns | **$250** |
| **M4 Report** | Markdown paper + tables/figures generated from runs | Every number traces to a log | $0 |
| **M5a Deep research** | 25 cases × 2 arms × 3 repeats | Rubric validated against human review | **$330** |
| **M5b PulseBI** | 15 specs × 2 arms × 3 repeats | Gates checked with screenshots | **$70** |

Hard caps are enforced in code (reserve before each call; refuse paid calls when no cap is set). M5 does not delay the SQL release.

## 8. Risks

- **Composer access:** without a model API, Composer cannot be in the core table (exploratory track only).
- **OpenAI key** is not configured: the GPT arm is blocked until one is added.
- **Prices move:** all estimates use unverified planning prices (COST_ESTIMATE.md); re-verify on official pages before M2.
- **ValuePulse context is proprietary:** we publish the exported snapshots, not the generator.
- **Anthropic credit ran out twice today:** set a console spend limit before M2.
- **Small T3/T4 sets** give wide confidence intervals: report as exploratory.

## 9. Repository layout (to build in M1)

```
research/contextlift-bench/
  README.md  PLAN.md  COST_ESTIMATE.md
  pyproject.toml  uv.lock  .env.example
  configs/{models,contexts,experiments}/
  data/{manifests,splits,custom_tasks}/      # gold kept under data/eval_only/ (never read by generators)
  contexts/{bird,generic,valuepulse}/        # exported snapshots
  prompts/
  src/vpbench/{datasets,providers,context,evaluation,tools,analysis}/
  tests/  scripts/
  runs/<run_id>/{manifest.json,requests.jsonl,responses.jsonl,scores.jsonl,costs.jsonl}
  reports/  paper/  docs/
```
