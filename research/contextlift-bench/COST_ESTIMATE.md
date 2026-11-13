# ContextLift Bench: cost and time estimate

Prepared Nov 13, 2026 (revised: small models only, GPT via Azure OpenAI, no stronger reference model).
Reproduce with `python3 scripts/estimate.py`. **Estimates only: no paid run has happened.**

## Models and planning prices (unverified; check official pages before any paid run)

| Model | Access | Input $/1M | Output $/1M | Note |
|---|---|---|---|---|
| Claude Haiku 5.5 | Anthropic API | 0.10 | 0.50 | Prompts ≤100K tokens ($0.50/$2.50 above) |
| GPT-5.4 mini | Azure OpenAI (`valuepulse.openai.azure.com`) | 0.75 | 4.50 | Global Standard assumed equal to OpenAI list price; verify on the Azure pricing page |
| GPT-5.4 nano (optional) | Azure OpenAI | 0.20 | 1.25 | Same check |
| Cursor Composer 2.5 (exploratory) | Cursor agent only | 0.50 | 2.50 | Not in totals; billed through Cursor usage |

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
| GPT-5.4 mini (Azure) | $0.0038 | $0.0052 | $0.0312 |
| GPT-5.4 nano (Azure, optional) | $0.0010 | $0.0014 | $0.0083 |

## Estimate by milestone (core: Haiku 5.5 + GPT-5.4 mini)

| Milestone | Design | Haiku 5.5 | GPT-5.4 mini | **Total** |
|---|---|---|---|---|
| M0–M1 offline | Inventory, harness, mock runs | – | – | **$0** |
| M2 pilot | 60 Q × C0/C1/C3 × 3 repeats | $0.93 | $7.24 | **$8** |
| M3 core SQL | 500 frozen Q × C0–C4 × evidence on/off | $10.38 | $80.10 | **$90** |
| M5a deep research | 25 cases × C1/C3 × 3 repeats | $12.59 | $97.20 | **$110** |
| M5b PulseBI | 15 specs × C1/C3 × 3 repeats | $2.28 | $18.43 | **$21** |
| Judging + context preparation | Cross-grading (each model judges the other) + enrichment of 11 BIRD DBs | | | **~$3** |

| | Total | With 25% contingency |
|---|---|---|
| **Core (Haiku 5.5 + GPT-5.4 mini)** | **$232** | **$290** |
| Core + GPT-5.4 nano | $287 | $359 |

Milestone spend caps (enforced in code): M2 $15, M3 $115, M5a $140, M5b $30. Also set an Anthropic console spend limit
and an Azure budget alert.

## How to cut cost further

- Prompt caching of the ValuePulse context as a labelled cache-on track (about 90% less C3/C4 input).
- Drop the evidence-on track in M3 (−50% of M3) if the pilot answers that question.
- Run nano instead of mini (about 4× cheaper) if mini is not required.

## Time

| | Calendar time |
|---|---|
| M0–M1 build (offline harness, tests) | 1–2 working sessions |
| Azure deployment of gpt-5.4-mini | minutes in the portal (plus quota check) |
| M2 pilot run | about 1 hour |
| M3 core run | about 3–6 hours at concurrency 2 |
| M5a / M5b | about 1 day each including human review |
