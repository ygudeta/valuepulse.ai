# Decisions log

## Open (need an owner before M2)

| # | Decision | Options | Recommendation |
|---|---|---|---|
| 1 | GPT-5.4 nano as a second OpenAI tier | Add / skip | Optional (+$55) |
| 2 | Azure deployment | Create `gpt-5.4-mini` (2026-03-17) on `valuepulse.openai.azure.com` in the portal, or install the Azure CLI | Required before any GPT run; check tokens-per-minute quota |
| 3 | Composer bridge for research/PulseBI | Build the local OpenAI-compatible bridge on cursor-sdk / SQL tiers only | Build it in M1 (needed to run Composer inside ValuePulse agents) |
| 4 | Core size | 500 frozen questions ($151) / full dev 1,534 ($463) | 500 frozen, stratified, disjoint from pilot |
| 5 | Evidence-on track in M3 | Keep / drop | Keep for the pilot; decide for M3 from pilot results |
| 6 | Spend caps | M2 $20, M3 $190, M5a $220, M5b $45 | As listed; also Anthropic, Azure and Cursor spend limits |
| 7 | ValuePulse context export | What can be published | Publish exported snapshots for the 11 BIRD DBs (public data) |
| 8 | Engine for core SQL | SQLite (native) / local Postgres-MySQL-MSSQL-Oracle copies | SQLite for the official evaluator; engines as an extension |

## Made

- 2026-11-13: name **ContextLift Bench**; folder `research/contextlift-bench` in `ygudeta/valuepulse.ai`.
- 2026-11-13: pin BIRD dev `dev_20240627/dev.json` as the question source of truth.
- 2026-11-13: T3 (research) and T4 (PulseBI) are custom extensions, reported separately from BIRD EX.
- 2026-11-13 (owner): **no stronger reference model**; small models only, with comparable settings; GPT runs on **Azure OpenAI**.
- 2026-11-13: research answers are cross-graded (each model judges the other's, never its own) plus blinded human review, because a small judge grading itself is biased.
- 2026-11-13: Composer 2.5 joins the core study through the official Cursor SDK (owner's suggestion). Smoke test: correct SQL in 3.0 s, tools disabled, empty sandbox cwd, 3,441 billed input tokens for a ~70-token prompt. Max tokens, reasoning effort and temperature can't be set: results labelled "matched where possible".
