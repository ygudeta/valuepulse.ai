# ContextLift Bench: cost and time estimate

Prepared Nov 13, 2026. Reproduce with `python3 scripts/estimate.py`. **Estimates only: no paid run has happened.**

## Planning prices (unverified; check official pages before any paid run)

| Model | Input $/1M | Output $/1M | Source (accessed Nov 13, 2026) |
|---|---|---|---|
| Claude Haiku 5.5 | 0.10 | 0.50 | Anthropic model notes (prompts ≤100K tokens; $0.50/$2.50 above) |
| OpenAI GPT-5.4 mini | 0.75 | 4.50 | Third-party pricing pages; OpenAI's own page not reproduced. Nano is $0.20/$1.25 |
| Cursor Composer 2.5 | 0.50 | 2.50 | Third-party pages; Cursor docs to confirm. No documented model API (exploratory only) |
| Claude Sonnet 5.5 (reference) | 2.00 | 10.00 | Anthropic model notes |

## Token assumptions (measured where possible)

| Item | Tokens | Basis |
|---|---|---|
| C0 schema-only SQL prompt | 1,500 in | Measured BIRD dev DDL ≈ 920 tokens (question-weighted) + instructions |
| C1 + BIRD descriptions | 3,300 in | Measured description CSVs ≈ 1,760 tokens |
| C2 + generic profiling | 8,000 in | Assumed until built |
| C3 / C4 ValuePulse context | 38,000 in | Measured: average PulseIQ SQL-generation call today (242 calls) |
| SQL output | 600 out | SQL + visible reasoning allowance |
| Deep research task | 714,000 in / 25,000 out | Measured: average of 12 PulseIQ research sessions (16 calls each) |
| PulseBI build | 153,000 in / 20,000 out | Measured: average of 25 dashboard sessions (15 calls each) |

## Cost per call (SQL)

| Model | C0 | C1 | C3 (ValuePulse) |
|---|---|---|---|
| Haiku 5.5 | $0.0004 | $0.0006 | $0.0041 |
| GPT-5.4 mini | $0.0038 | $0.0052 | $0.0312 |
| Composer 2.5 | $0.0022 | $0.0032 | $0.0205 |
| Sonnet 5.5 (ref) | $0.0090 | $0.0126 | $0.0820 |

ValuePulse context is the cost driver: at 38K tokens it costs about 7–8× more per call than C1. The study measures whether
that buys enough accuracy, and the budget-matched view tests a trimmed version.

## Estimate by milestone

| Milestone | Design | Haiku | GPT mini | Composer | Sonnet ref | **Total** |
|---|---|---|---|---|---|---|
| M0–M1 offline | Inventory, harness, mock runs | – | – | – | – | **$0** |
| M2 pilot | 60 Q × C0/C1/C3 × 3 repeats (ref × 1) | $0.93 | $7.24 | $4.66 | $6.22 | **$19** |
| M3 core SQL (recommended) | 500 Q × C0–C4 × evidence on/off (ref: C1, C3) | $10.38 | $80.10 | $51.90 | $47.30 | **$190** |
| M3 alternative | Full dev 1,534 Q, same design | $31.85 | $245.75 | $159.23 | $145.12 | $582 |
| M5a deep research | 25 cases × C1/C3 × 3 repeats (ref × 1) + LLM judge $27.50 | $12.59 | $97.20 | $62.92 | $83.90 | **$284** |
| M5b PulseBI | 15 specs × C1/C3 × 3 repeats (ref × 1) | $2.28 | $18.43 | $11.38 | $15.18 | **$47** |
| Context preparation | ValuePulse enrichment of 11 BIRD DBs (~75 tables) + generic baseline | | | | | **~$2** |

| | Total | With 25% contingency (retries, warm-up, price drift) |
|---|---|---|
| **Recommended plan (500-question core)** | **$542** | **$678** |
| Full-dev plan (1,534-question core) | $935 | $1,168 |

Composer is about 20% of each total. If it stays exploratory (no model API), the core-study cost drops accordingly; its
system-level track is billed through Cursor usage, recorded separately, and never compared with token prices.

## How to cut cost

- **Prompt caching** of the ValuePulse context (identical across a database's questions) cuts C3/C4 input about 90% on
  Anthropic models. Run it as a separate, labelled cache-on track: the primary track keeps a controlled cache policy.
- **Drop evidence-on** in M3 (−50% of M3) if the evidence question is answered well enough by the pilot.
- **Use nano instead of mini** for OpenAI (~3.5× cheaper), or run both if the budget allows.

## Time

| | Calendar time |
|---|---|
| M0–M1 build (offline harness, tests) | 1–2 working sessions |
| M2 pilot run | about 1–2 hours of API time |
| M3 core run | about 4–8 hours (at low concurrency, to keep latency comparable) |
| M5a/M5b | about 1 day each including human review |

## Spend controls

Hard caps per milestone (M2 $40, M3 $250, M5a $330, M5b $70) are enforced in code with pre-call reservations. Set an
Anthropic console spend limit as well: the account ran out of credit twice on Nov 13, 2026.
