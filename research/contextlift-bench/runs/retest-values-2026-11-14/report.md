# Run retest-values-2026-11-14

| Model | Arm | Evidence | n | EX % | Median ms | p90 ms | Cost $ | $ / correct | Outcomes |
|---|---|---|---|---|---|---|---|---|---|
| claude-haiku-5-5 | C0 | off | 125 | 49.6 | 1513 | 2716 | 0.0377 | 0.00061 | correct 62, wrong_result 63 |
| claude-haiku-5-5 | C1 | off | 125 | 52.0 | 1440 | 2571 | 0.0658 | 0.00101 | correct 65, wrong_result 60 |
| claude-haiku-5-5 | C2 | off | 125 | 56.8 | 1461 | 2337 | 0.1112 | 0.00157 | correct 71, execution_error 1, wrong_result 53 |
| claude-haiku-5-5 | C3n | off | 125 | 50.4 | 1632 | 2510 | 0.3007 | 0.00477 | correct 63, wrong_result 62 |
| claude-haiku-5-5 | C3v | off | 125 | 48.8 | 1636 | 2894 | 0.347 | 0.00569 | correct 61, wrong_result 64 |
| claude-haiku-5-5 | C4n | off | 125 | 46.4 | 1641 | 3076 | 0.2728 | 0.0047 | correct 58, execution_error 1, wrong_result 66 |
| claude-haiku-5-5 | C4v | off | 125 | 46.4 | 1610 | 2745 | 0.3183 | 0.00549 | correct 58, wrong_result 67 |
| composer-2.5 | C0 | off | 125 | 48.0 | 4191 | 11732 | 0.5062 | 0.00844 | correct 60, timeout 1, wrong_result 64 |
| composer-2.5 | C1 | off | 125 | 47.2 | 3660 | 9105 | 0.5619 | 0.00952 | correct 59, timeout 1, wrong_result 65 |
| composer-2.5 | C2 | off | 125 | 53.6 | 3854 | 9711 | 0.7516 | 0.01122 | correct 67, syntax_error 1, timeout 1, wrong_result 56 |
| composer-2.5 | C3n | off | 125 | 47.2 | 4120 | 9114 | 1.2869 | 0.02181 | correct 59, execution_error 3, timeout 2, wrong_result 61 |
| composer-2.5 | C3v | off | 125 | 47.2 | 4241 | 9622 | 1.4463 | 0.02451 | correct 59, execution_error 2, wrong_result 64 |
| composer-2.5 | C4n | off | 125 | 42.4 | 4848 | 12698 | 1.2746 | 0.02405 | correct 53, execution_error 5, wrong_result 67 |
| composer-2.5 | C4v | off | 125 | 46.4 | 4687 | 10280 | 1.401 | 0.02415 | correct 58, execution_error 3, timeout 1, wrong_result 63 |
| gpt-6-luna | C0 | off | 125 | 40.0 | 2779 | 5219 | 0.0262 | 0.00052 | correct 50, wrong_result 75 |
| gpt-6-luna | C1 | off | 125 | 46.4 | 2856 | 4767 | 0.0443 | 0.00076 | correct 58, wrong_result 67 |
| gpt-6-luna | C2 | off | 125 | 52.8 | 2621 | 4187 | 0.0751 | 0.00114 | correct 66, wrong_result 59 |
| gpt-6-luna | C3n | off | 125 | 44.0 | 2861 | 4447 | 0.1844 | 0.00335 | correct 55, execution_error 1, wrong_result 69 |
| gpt-6-luna | C3v | off | 125 | 46.4 | 2906 | 4735 | 0.2167 | 0.00374 | correct 58, wrong_result 67 |
| gpt-6-luna | C4n | off | 125 | 43.2 | 3007 | 5012 | 0.165 | 0.00305 | correct 54, wrong_result 71 |
| gpt-6-luna | C4v | off | 125 | 39.2 | 3080 | 5100 | 0.1956 | 0.00399 | correct 49, wrong_result 76 |
