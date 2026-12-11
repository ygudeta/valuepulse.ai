# Run retest5-pertask-2026-11-14

| Model | Arm | Evidence | n | EX % | Median ms | p90 ms | Cost $ | $ / correct | Outcomes |
|---|---|---|---|---|---|---|---|---|---|
| claude-haiku-5-5 | C1 | off | 125 | 58.4 | 1320 | 2149 | 0.064 | 0.00088 | correct 73, execution_error 1, wrong_result 51 |
| claude-haiku-5-5 | C2 | off | 125 | 61.6 | 1296 | 2176 | 0.1097 | 0.00142 | correct 77, wrong_result 48 |
| claude-haiku-5-5 | C4x | off | 125 | 59.2 | 1681 | 2405 | 0.3489 | 0.00472 | correct 74, wrong_result 51 |
| claude-haiku-5-5 | C4y | off | 125 | 57.6 | 1415 | 2579 | 0.1968 | 0.00273 | correct 72, wrong_result 53 |
| claude-haiku-5-5 | C4z | off | 125 | 55.2 | 1390 | 2638 | 0.1837 | 0.00266 | correct 69, execution_error 2, wrong_result 54 |
| composer-2.5 | C1 | off | 125 | 54.4 | 3777 | 9586 | 0.5617 | 0.00826 | correct 68, wrong_result 57 |
| composer-2.5 | C2 | off | 125 | 51.2 | 3621 | 8101 | 0.7294 | 0.0114 | correct 64, execution_error 1, wrong_result 60 |
| composer-2.5 | C4x | off | 125 | 54.4 | 4114 | 7161 | 1.4569 | 0.02143 | correct 68, syntax_error 1, wrong_result 56 |
| composer-2.5 | C4y | off | 125 | 53.6 | 3763 | 8648 | 1.009 | 0.01506 | correct 67, wrong_result 58 |
| composer-2.5 | C4z | off | 125 | 48.0 | 3877 | 9225 | 0.9845 | 0.01641 | correct 60, execution_error 1, wrong_result 64 |
| gpt-6-luna | C1 | off | 125 | 47.2 | 2285 | 3939 | 0.0442 | 0.00075 | correct 59, execution_error 1, wrong_result 65 |
| gpt-6-luna | C2 | off | 125 | 52.8 | 2139 | 3782 | 0.0744 | 0.00113 | correct 66, wrong_result 59 |
| gpt-6-luna | C4x | off | 125 | 52.0 | 2319 | 4056 | 0.2209 | 0.0034 | correct 65, execution_error 1, timeout 1, wrong_result 58 |
| gpt-6-luna | C4y | off | 125 | 52.0 | 2147 | 3650 | 0.1281 | 0.00197 | correct 65, execution_error 2, wrong_result 58 |
| gpt-6-luna | C4z | off | 125 | 45.6 | 2358 | 3985 | 0.12 | 0.0021 | correct 57, execution_error 1, timeout 1, wrong_result 66 |
