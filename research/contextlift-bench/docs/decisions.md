# Decisions log

## Open (need an owner before M2)

| # | Decision | Options | Recommendation |
|---|---|---|---|
| 1 | OpenAI model | GPT-5.4 mini, GPT-5.4 nano, newer small tier | Run mini as "GPT small"; add nano if budget allows. Verify IDs live |
| 2 | OpenAI API key | Add `OPENAI_API_KEY` to a private env file | Required before any GPT run |
| 3 | Composer | Exploratory system-level track via Cursor agent / exclude | Exploratory track only, unless Cursor documents a model API |
| 4 | Core size | 500 frozen questions ($190) / full dev ($582) | 500 frozen, stratified, disjoint from pilot |
| 5 | Evidence-on track in M3 | Keep / drop | Keep for the pilot; decide for M3 from pilot results |
| 6 | Spend caps | M2 $40, M3 $250, M5a $330, M5b $70 | As listed; also set an Anthropic console limit |
| 7 | ValuePulse context export | What can be published | Publish exported snapshots for the 11 BIRD DBs (public data) |
| 8 | Engine for core SQL | SQLite (native) / local Postgres-MySQL-MSSQL-Oracle copies | SQLite for the official evaluator; engines as an extension |

## Made

- 2026-11-13: name **ContextLift Bench**; folder `research/contextlift-bench` in `ygudeta/valuepulse.ai`.
- 2026-11-13: pin BIRD dev `dev_20240627/dev.json` as the question source of truth.
- 2026-11-13: T3 (research) and T4 (PulseBI) are custom extensions, reported separately from BIRD EX.
