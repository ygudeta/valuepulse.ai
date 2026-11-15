# Run retest2-layout-2026-11-14

| Model | Arm | Evidence | n | EX % | Median ms | p90 ms | Cost $ | $ / correct | Outcomes |
|---|---|---|---|---|---|---|---|---|---|
| claude-haiku-5-5 | C0 | off | 125 | 60.8 | 1388 | 2617 | 0.0375 | 0.00049 | correct 76, wrong_result 49 |
| claude-haiku-5-5 | C1 | off | 125 | 66.4 | 1420 | 2254 | 0.0657 | 0.00079 | correct 83, wrong_result 42 |
| claude-haiku-5-5 | C2 | off | 125 | 61.6 | 1511 | 2548 | 0.112 | 0.00145 | correct 77, wrong_result 48 |
| claude-haiku-5-5 | C4c | off | 125 | 58.4 | 1607 | 2416 | 0.341 | 0.00467 | correct 73, wrong_result 52 |
| claude-haiku-5-5 | C4l | off | 125 | 60.8 | 1722 | 2799 | 0.2666 | 0.00351 | correct 76, wrong_result 49 |
| claude-haiku-5-5 | C4p | off | 125 | 52.8 | 1749 | 2760 | 0.3413 | 0.00517 | correct 66, execution_error 1, wrong_result 58 |
| claude-haiku-5-5 | C4v | off | 125 | 55.2 | 1651 | 2855 | 0.3177 | 0.0046 | correct 69, execution_error 1, syntax_error 1, wrong_result 54 |
| composer-2.5 | C0 | off | 125 | 51.2 | 4154 | 12559 | 0.5419 | 0.00847 | correct 64, execution_error 1, wrong_result 60 |
| composer-2.5 | C1 | off | 125 | 55.2 | 3664 | 7467 | 0.5728 | 0.0083 | correct 69, execution_error 1, wrong_result 55 |
| composer-2.5 | C2 | off | 125 | 61.6 | 4160 | 7627 | 0.768 | 0.00997 | correct 77, wrong_result 48 |
| composer-2.5 | C4c | off | 125 | 51.2 | 4247 | 9480 | 1.4715 | 0.02299 | correct 64, wrong_result 61 |
| composer-2.5 | C4l | off | 125 | 50.4 | 4200 | 11339 | 1.2727 | 0.0202 | correct 63, timeout 1, wrong_result 61 |
| composer-2.5 | C4p | off | 125 | 52.8 | 4631 | 10526 | 1.5302 | 0.02318 | correct 66, wrong_result 59 |
| composer-2.5 | C4v | off | 125 | 47.2 | 4254 | 8506 | 1.3912 | 0.02358 | correct 59, execution_error 3, wrong_result 63 |
| gpt-6-luna | C0 | off | 125 | 45.6 | 2825 | 4976 | 0.0267 | 0.00047 | correct 57, timeout 1, wrong_result 67 |
| gpt-6-luna | C1 | off | 125 | 52.8 | 2471 | 4798 | 0.045 | 0.00068 | correct 66, timeout 1, wrong_result 58 |
| gpt-6-luna | C2 | off | 125 | 54.4 | 2302 | 4353 | 0.0755 | 0.00111 | correct 68, timeout 1, wrong_result 56 |
| gpt-6-luna | C4c | off | 125 | 49.6 | 2735 | 4904 | 0.2161 | 0.00349 | correct 62, execution_error 1, wrong_result 62 |
| gpt-6-luna | C4l | off | 125 | 52.0 | 2430 | 4248 | 0.17 | 0.00261 | correct 65, wrong_result 60 |
| gpt-6-luna | C4p | off | 125 | 48.8 | 2525 | 4371 | 0.2158 | 0.00354 | correct 61, timeout 1, wrong_result 63 |
| gpt-6-luna | C4v | off | 125 | 43.2 | 2935 | 4877 | 0.1974 | 0.00366 | correct 54, execution_error 1, wrong_result 70 |
