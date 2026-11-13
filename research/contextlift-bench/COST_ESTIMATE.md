# ContextLift Bench: cost and time estimate

Prepared Nov 13, 2026 (revised: small models only; GPT-6 Luna via the OpenAI API; Composer via the Cursor SDK; no stronger reference model).
Reproduce with `python3 scripts/estimate.py`. **Estimates only: no paid run has happened.**

## Models and prices (Standard tier; re-check before any paid run)

| Model | Access | Input $/1M | Output $/1M | Note |
|---|---|---|---|---|
| Claude Haiku 5.5 | Anthropic API | 0.10 | 0.50 | Prompts ≤100K tokens ($0.50/$2.50 above) |
| GPT-6 Luna | OpenAI API | 0.10 | 0.50 | Official OpenAI pricing page, read Nov 13, 2026; cached input $0.01 |
| GPT-5 nano (optional) | OpenAI API | 0.05 | 0.40 | Same page; cheapest OpenAI model, older generation |
| Cursor Composer 2.5 | Cursor SDK (`cursor-sdk` 1.3.1) | 0.50 | 2.50 | Plus ~3,370 hidden input tokens per call (measured); the SDK reports billed tokens and cost per run |

## Token assumptions (measured where possible)

| Item | Tokens | Basis |
|---|---|---|
| C0 schema-only SQL prompt | 1,500 in | Measured BIRD dev DDL ≈ 920 tokens + instructions |
| C1 + BIRD descriptions | 3,300 in | Measured description CSVs ≈ 1,760 tokens |
| C2 + generic profiling | 8,000 in | Assumed until built |
| C3 / C4 ValuePulse context | 38,000 in | Measured: average PulseIQ SQL-generation call (242 calls, Nov 13) |
| SQL output | 600 out | Typical; cap is 2,048 for every model |
| Deep research task | 714,000 in / 25,000 out | Measured: 12 PulseIQ research sessions |
| PulseBI build | 153,000 in / 20,000 out | Measured: 25 dashboard sessions |

## Cost per SQL call

| Model | C0 | C1 | C3 (ValuePulse) |
|---|---|---|---|
| Haiku 5.5 | $0.0004 | $0.0006 | $0.0041 |
| GPT-6 Luna | $0.0004 | $0.0006 | $0.0041 |
| Composer 2.5 (Cursor SDK, incl. overhead) | $0.0039 | $0.0048 | $0.0222 |
| GPT-5 nano (optional) | $0.0003 | $0.0004 | $0.0021 |

## Estimate by milestone (core: Haiku 5.5 + GPT-6 Luna + Composer 2.5)

| Milestone | Design | Haiku 5.5 | GPT-6 Luna | Composer 2.5 | **Total** |
|---|---|---|---|---|---|
| M0–M1 offline | Inventory, harness, mock runs, Composer bridge | – | – | – | **$0** (plus cents of smoke tests) |
| M2 pilot | 60 Q × C0/C1/C3 × 3 repeats | $0.93 | $0.93 | $5.57 | **$7** |
| M3 core SQL | 500 frozen Q × C0–C4 × evidence on/off | $10.38 | $10.38 | $60.33 | **$81** |
| M5a deep research | 25 cases × C1/C3 × 3 repeats | $12.59 | $12.59 | $62.92 | **$88** |
| M5b PulseBI | 15 specs × C1/C3 × 3 repeats | $2.28 | $2.28 | $11.38 | **$16** |
| Judging + context preparation | Cross-grading + enrichment of 11 BIRD DBs | | | | **~$3** |

| | Total | With 25% contingency |
|---|---|---|
| **Core (Haiku 5.5 + GPT-6 Luna + Composer 2.5)** | **$196** | **$245** |
| Core + GPT-5 nano | $211 | $264 |

Composer is about 71% of the spend: at $0.50 / $2.50 plus ~3.4K hidden tokens per call it costs 5× Haiku and Luna.

Milestone spend caps (enforced in code): M2 $10, M3 $100, M5a $110, M5b $20. Also set Anthropic, OpenAI and Cursor
spend limits.

## How to cut cost further

- Prompt caching of the ValuePulse context as a labelled cache-on track (about 90% less C3/C4 input).
- Drop the evidence-on track in M3 (−50% of M3) if the pilot answers that question.
- Run Composer on the SQL tiers only (−$74), if its research/PulseBI results matter less.

## Time

| | Calendar time |
|---|---|
| M0–M1 build (offline harness, tests) | 1–2 working sessions |
| M2 pilot run | about 1 hour |
| M3 core run | about 3–6 hours at concurrency 2 |
| M5a / M5b | about 1 day each including human review |
