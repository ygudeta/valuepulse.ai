# ContextLift Bench: plan

Prepared Nov 13, 2026. Implements [docs/source-protocol.md](docs/source-protocol.md). Plan only: nothing has been run.

## 1. Questions we answer

1. On identical tasks and settings (matched as far as each API allows), how do Claude Haiku 5.5, OpenAI GPT-6 Luna and Cursor Composer 2.5 differ in **accuracy, latency and cost**?
2. Does **ValuePulse context** improve accuracy over schema-only, BIRD's own descriptions, and a generic enrichment baseline?
3. Does the gain hold when context size is **matched** (ValuePulse context is ~14× larger today, see §5)?
4. How much gain remains **without BIRD's question-specific evidence** (the realistic enterprise case)?
5. Can economical models complete **deep research** and **PulseBI builds** reliably?
6. For a target quality and latency, **which model + context is cheapest**?

ValuePulse is a hypothesis to test, not a presumed winner. A negative result is a valid result.

## 2. Task tiers (two separate difficulty axes)

| Tier | What | Gold / acceptance | Size (final) |
|---|---|---|---|
| T1 Simple SQL | BIRD `simple` questions | Official BIRD execution accuracy (EX) | part of a 125-question frozen set |
| T2 Medium/hard SQL | BIRD `moderate` + `challenging` | Official EX | part of the same set |
| T3 Deep research | 6 multi-part questions on BIRD DBs (incl. at least one unanswerable) | Claim/evidence spec: required facts, numeric checks, citations, required abstentions; blinded human review plus **cross-grading** (each model judges the other's answers, never its own; disagreements go to a human) | 6 cases |
| T4 PulseBI build | 4 dashboard specs on BIRD DBs | Acceptance gates: valid board, correct metric/aggregation/filters, values match a reference query, usable visual; screenshot review | 4 specs |

BIRD difficulty labels stay as distributed. T3/T4 are **custom ValuePulse extensions**, reported separately and never
blended into BIRD scores.

## 3. Models (small models only, no stronger reference)

| Model | Access | Exact ID | Status |
|---|---|---|---|
| Claude Haiku 5.5 | Anthropic API (direct) | `claude-haiku-5-5` | Ready |
| GPT-6 Luna | **OpenAI API** (direct) | `gpt-6-luna` | **Verified Nov 13**: correct SQL in 2.1 s with `reasoning_effort: low` and `max_completion_tokens`; no hidden prompt overhead. Same list price as Haiku 5.5 ($0.10 / $0.50 per 1M), OpenAI's newest small tier |
| GPT-5 nano (optional) | OpenAI API | `gpt-5-nano` | Cheapest OpenAI model ($0.05 / $0.40), two generations older |
| Cursor Composer 2.5 | Official **Cursor SDK** (`cursor-sdk` 1.3.1, `Agent.prompt`) | `composer-2.5` | **Verified Nov 13**: correct SQL in 3.0 s with tools disabled; billed 3,441 input tokens for a ~70-token prompt (Cursor adds ~3.4K tokens of its own instructions per call) |

No stronger reference model: the study compares small models with each other and across context levels.

ValuePulse already routes any AI component to any provider (AI Models page, OpenAI included), so the research
and PulseBI tiers run the **real** ValuePulse agents with the model swapped per run. For Composer this needs a small
**local bridge**: an OpenAI-compatible endpoint built on `cursor-sdk`, registered like the existing local providers
(LM Studio / Ollama). It is built and tested in M1.

**Composer safety and fairness rules:** `tools=[]` (no tools), an empty sandbox folder as `cwd` (the agent can't read or
change any repo), Cursor's hidden instruction overhead logged per call and reported, and a column in every table saying
which settings could not be matched (below).

## 3a. Comparable parameters

Parameter counts are not disclosed for Haiku 5.5, GPT-5.4 mini or Composer, so models are matched by **tier** (price and
latency class) and every **run setting** is held identical:

| Setting | Value (same for every model) |
|---|---|
| Prompt and context | Byte-identical prompt text and serialized context per arm; same output contract |
| Output format | One JSON object `{sql, answer_basis}` validated against the same schema (Anthropic: JSON output; OpenAI: `response_format` json_schema; Composer: prompt-enforced, validated after) |
| Max output tokens | 2,048 for SQL; 16,000 for research and PulseBI |
| Reasoning effort | Haiku `effort` and Luna `reasoning_effort` set to **low** for SQL, **medium** for research and PulseBI (both verified to accept it); the pilot also runs the other level as a sensitivity check |
| Temperature / top-p | Provider defaults (Haiku 5.5 rejects non-default sampling; OpenAI reasoning models fix them). Variation is measured by repeats |
| Tools | None for SQL; the same ValuePulse tools for research and PulseBI |
| Timeout, retries | 120 s per call; retry transport errors only, at most 2; every attempt billed and logged |
| Concurrency, region | Concurrency 2, interleaved model order; record each provider's reported region / inference geography |
| Caching | Primary track: no explicit caching. OpenAI and Cursor cache long prompts automatically: cached tokens are logged. A labelled cache-on track can follow |

**What Composer can't match:** the Cursor SDK has no setting for max output tokens, reasoning effort or temperature, and
it adds ~3.4K tokens of its own instructions. Composer results carry a "matched where possible" label; the prompt,
context, tools (none), timeout, retries and concurrency are identical.

## 4. Data and leakage policy

- Pin BIRD dev release **dev_20240627** (local, `dev.json` sha256 `630272f2b1c44d8c…`). 1,534 questions, 11 databases.
  `question_catalog.csv` (split label `dev_20251106`) is a locally generated catalog of the same 1,534 questions, so we
  pin `dev.json` as the source of truth.
- Official evaluator and licence files are **not** in the local copy: fetch from the BIRD GitHub at a pinned commit and
  record checksums.
- Frozen splits, saved with seed and selection code:
  - **smoke**: 11 questions (1 per DB)
  - **pilot/tuning**: 15 questions, stratified by DB × difficulty
  - **final**: 125 questions (about 11 per database), disjoint from the pilot, natural difficulty proportions (or reweighted, disclosed)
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
Status Nov 13, 2026: **M0 and M1 done** (inventory, frozen splits, harness, 20 offline tests incl. parity with BIRD's
official evaluator, Composer bridge). **M2 pilot done** ($1.80; docs/pilot-results.md). **M3 core SQL, M5a research and M5b boards done Nov 14** (about $27 total; docs/REPORT.md). Publication waits on decision 9 (BIRD licence).

| **M0 Inventory** | `docs/inventory.md`: counts, checksums, evaluator, licences | Verified local artifacts | $0 |
| **M1 Offline harness** | `vpbench` CLI (Python, uv): loader, frozen splits, gold isolation, context adapters C0–C4, provider interface + mock, logging, cost cap, resume, evaluator | Smoke run with the **mock** provider, no API keys, no gold leakage | $0 |
| **M2 Paid pilot** | 15 Q × C0/C1/C3 × 3 repeats × Haiku + GPT-6 Luna + Composer | Results reconciled with logs; variance measured | **$3** |
| **M3 Core SQL study** | 125 Q × C0–C4 × evidence on/off | Pre-registered; complete logs; no selective reruns | **$25** |
| **M4 Report** | Markdown paper + tables/figures generated from runs | Every number traces to a log | $0 |
| **M5a Deep research** | 6 cases × 2 arms × 3 repeats | Rubric validated against human review | **$25** |
| **M5b PulseBI** | 4 specs × 2 arms × 3 repeats | Gates checked with screenshots | **$6** |

Hard caps are enforced in code (reserve before each call; refuse paid calls when no cap is set). M5 does not delay the SQL release.

## 8. Risks

- **Composer settings:** max tokens, reasoning effort and temperature can't be set through the SDK; results are labelled.
- **Composer bridge** for research/PulseBI is new code (M1) and adds a small per-call agent start-up time: measured separately.
- **No size disclosure:** "comparable" means same tier and price class and identical settings, not proven equal parameter counts.
- **OpenAI rate limits:** check the key's tokens-per-minute limit for `gpt-6-luna` covers concurrency 2 with 38K-token prompts.
- **Tokenizers differ:** the same prompt was 93 tokens on Haiku and 43 on Luna, so cost is compared in dollars, never token counts.
- **Prices move:** all estimates use unverified planning prices (COST_ESTIMATE.md); re-verify on official pages before M2.
- **ValuePulse context is proprietary:** we publish the exported snapshots, not the generator.
- **Anthropic credit ran out twice today:** set a console spend limit before M2.
- **Reduced sizes (owner, Nov 13: −75%)**: 125 SQL questions give roughly ±8–9 percentage-point confidence intervals per
  model, enough to see large context effects but not small ones. 6 research questions and 4 boards are case studies:
  reported as exploratory, with no significance claims. Scale up later by re-running with larger frozen splits.

## 9. Publication (open release of all testing)

Owner decision, Nov 13, 2026: **publish the exported ValuePulse context; keep ValuePulse's prompts and product code private.**

| Published | Format |
|---|---|
| Per-question records: question ID, database, difficulty, hint on/off, model + exact version + settings, context arm and a link to the exact context, prompt, raw model output, parsed SQL, its result, BIRD gold result, score, failure type, latency, tokens, cost | JSONL + Parquet |
| Exported ValuePulse context snapshots for the 11 BIRD databases (semantic views, classifications, KPIs, ontology, relationships) | JSON, one file per database |
| The benchmark harness, its neutral SQL prompt and the generic-enrichment baseline | Code |
| Research answers, judge scores and notes; PulseBI board definitions and screenshots | JSONL, JSON, PNG |
| Aggregate tables, charts, HTML results page, paper | Generated from the records |

| Not published | Why |
|---|---|
| ValuePulse SQL-generation prompt and dialect rules, agent prompts, product code | Owner's IP decision |
| API keys, headers, local paths | Secrets: a scrubber runs before every release and fails the build on any match |
| Hidden model reasoning | Not exposed by providers; only token counts are published |
| Cursor's injected instructions | Not visible to us; the measured overhead is reported |
| The BIRD databases themselves | Download script + checksums point to BIRD's official copy |

Consequences:
- **T1/T2 (SQL) are fully reproducible**: the harness prompt is public and identical across models and arms; only the
  context changes, and every context is published.
- **T3/T4 (research, PulseBI) run inside ValuePulse's agents**: their published records keep the question, exported
  context, final answer or board, scores, time and cost, but replace internal prompt text with a SHA-256 fingerprint.
  The report states that these tiers cannot be re-run independently.

Licensing (corrected Nov 13, 2026 after reading BIRD's README at commit `dec31ae`): BIRD data is **CC BY-NC 4.0** and
"constructed and distributed for academic use instead of commercial use"; non-academic use needs permission from the
BIRD team (bird.bench23@gmail.com). Because ValuePulse is a commercial product, **ask the BIRD team before running the
paid study or publishing** (open decision 9). BIRD-derived records (questions, gold SQL, descriptions, results built
from them) are released under CC BY-NC 4.0 with attribution, or under whatever the BIRD team grants. The evaluator code
is MIT (Alibaba Research). Harness code under Apache-2.0, docs under CC BY 4.0. Each model provider's output terms are re-checked at release and recorded in
`THIRD_PARTY_NOTICES.md`.

Where: a **separate public repo** (`contextlift-bench`), created at release time from the open parts of this folder;
GitHub Pages for the results page; optional Hugging Face dataset and Zenodo DOI. Nothing is published without the
owner's approval. Mock results carry a flag that keeps them out of every published table, and failed or retried runs
stay in the released records.

## 10. Repository layout (to build in M1)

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
