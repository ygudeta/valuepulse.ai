# Run retest4-certified-2026-11-14

| Model | Arm | Evidence | n | EX % | Median ms | p90 ms | Cost $ | $ / correct | Outcomes |
|---|---|---|---|---|---|---|---|---|---|
| claude-haiku-5-5 | C4x | off | 125 | 60.8 | 1600 | 2409 | 0.3506 | 0.00461 | correct 76, wrong_result 49 |
| composer-2.5 | C4x | off | 125 | 58.4 | 4003 | 9641 | 1.4788 | 0.02026 | correct 73, timeout 1, wrong_result 51 |
| gpt-6-luna | C4x | off | 125 | 51.2 | 2122 | 3659 | 0.2218 | 0.00346 | correct 64, timeout 1, wrong_result 60 |
