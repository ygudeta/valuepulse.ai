# ContextLift Bench: cost and time estimate

Prepared Nov 13, 2026 (revised: small models only; GPT-6 Luna via the OpenAI API; Composer via the Cursor SDK; no stronger reference model).
Reproduce with `python3 scripts/estimate.py`. **Estimates only: no paid run has happened.**

## Models and prices (Standard tier; re-check before any paid run)

| Model | Access | Input $/1M | Output $/1M | Note |
|---|---|---|---|---|
| Claude Haiku 5.5 | Anthropic API | 0.10 | 0.50 | Prompts ≤100K tokens ($0.50/$2.50 above) |
| GPT-6 Luna | OpenAI API | 0.10 | 0.50 | Official OpenAI pricing page, read Nov 13, 2026; cached input $0.01 |
| GPT-5 nano (optional) | OpenAI API | 0.05 | 0.40 | Same page; cheapest OpenAI model, older generation |
| Cursor Composer 2.5 | Cursor SDK (`cursor-sdk` 1.3.1) | 0.50 | 2.50 | Plus ~3,370 hidden input tokens per call (measured). **Fast variant is Cursor's default; the harness pins `fast=false`** (fast may bill differently) |

## Token assumptions (measured where possible)

| Item | Tokens | Basis |
|---|---|---|
| C0 schema-only SQL prompt | 1,000 in | Measured by `vpbench` (avg 875 schema tokens + prompt), Nov 13 |
| C1 + BIRD descriptions | 2,650 in | Measured by `vpbench` (avg 2,519 context tokens) |
| C2 + generic profiling | 4,250 in | Measured by `vpbench` (avg 4,106 context tokens; max 9,000) |
| C3 / C4 ValuePulse context | 12,800 / 11,150 in | Measured: exported ValuePulse semantic model per database (avg ~10K tokens) + C1/C0. The earlier 38K figure included ValuePulse's private prompt and rules, which the benchmark does not use |
| SQL output | 600 out | Typical; cap is 2,048 for every model |
| Deep research task | 714,000 in / 25,000 out | Measured: 12 PulseIQ research sessions |
| PulseBI build | 153,000 in / 20,000 out | Measured: 25 dashboard sessions |

## Cost per SQL call

| Model | C0 | C1 | C3 (ValuePulse) |
|---|---|---|---|
| Haiku 5.5 | $0.0004 | $0.0006 | $0.0016 |
| GPT-6 Luna | $0.0004 | $0.0006 | $0.0016 |
| Composer 2.5 (Cursor SDK, incl. overhead) | $0.0037 | $0.0045 | $0.0096 |
| GPT-5 nano (optional) | $0.0003 | $0.0004 | $0.0009 |

## Estimate by milestone (core: Haiku 5.5 + GPT-6 Luna + Composer 2.5; every tier cut by 75%)

| Milestone | Design | Haiku 5.5 | GPT-6 Luna | Composer 2.5 | **Total** |
|---|---|---|---|---|---|
| M0–M1 offline | Inventory, harness, mock runs, Composer bridge | – | – | – | **$0** (plus cents of smoke tests) |
| M2 pilot | 15 Q × C0/C1/C3 × 3 repeats | $0.11 | $0.11 | $0.80 | **$1** |
| M3 core SQL | 125 frozen Q × C0–C4 × evidence on/off | $1.17 | $1.17 | $7.96 | **$10** |
| M5a deep research | 6 cases × C1/C3 × 3 repeats | $3.02 | $3.02 | $15.10 | **$21** |
| M5b PulseBI | 4 specs × C1/C3 × 3 repeats | $0.61 | $0.61 | $3.04 | **$4** |
| Judging + context preparation | Cross-grading + enrichment of 11 BIRD DBs | | | | **~$2.50** |

| | Total | With 25% contingency |
|---|---|---|
| **Core (Haiku 5.5 + GPT-6 Luna + Composer 2.5)** | **$39** | **$49** |
| Core + GPT-5 nano | $42 | $53 |

Previous sizes (pilot 60, core 500, research 25, PulseBI 15) cost $196 ($245); see git history.

Milestone spend caps (enforced in code): M2 $3, M3 $25, M5a $25, M5b $6. Also set Anthropic, OpenAI and Cursor spend limits.

## How to cut cost further

- Prompt caching of the ValuePulse context as a labelled cache-on track (about 90% less C3/C4 input).
- Drop the evidence-on track in M3 (−50% of M3) if the pilot answers that question.
- Run Composer on the SQL tiers only (−$18), if its research/PulseBI results matter less.

## Time

| | Calendar time |
|---|---|
| M0–M1 build (offline harness, tests) | 1–2 working sessions |
| M2 pilot run | about 15 minutes |
| M3 core run | about 1–2 hours at concurrency 2 |
| M5a / M5b | about half a day each including human review |
