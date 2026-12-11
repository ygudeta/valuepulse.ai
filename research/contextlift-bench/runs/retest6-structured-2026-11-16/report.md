# Run retest6-structured-2026-11-16

| Model | Arm | Evidence | n | EX % | Median ms | p90 ms | Cost $ | $ / correct | Outcomes |
|---|---|---|---|---|---|---|---|---|---|
| claude-haiku-5-5 | C1 | off | 125 | 53.6 | 1737 | 2648 | 0.0661 | 0.00099 | correct 67, timeout 1, wrong_result 57 |
| claude-haiku-5-5 | C2 | off | 125 | 55.2 | 1764 | 2757 | 0.1119 | 0.00162 | correct 69, wrong_result 56 |
| claude-haiku-5-5 | C4s | off | 125 | 50.4 | 1817 | 3158 | 0.1989 | 0.00316 | correct 63, timeout 1, wrong_result 61 |
| claude-haiku-5-5 | C4w | off | 125 | 48.8 | 1799 | 3078 | 0.1797 | 0.00295 | correct 61, timeout 1, wrong_result 63 |
| composer-2.5 | C1 | off | 125 | 48.0 | 3987 | 9036 | 0.5688 | 0.00948 | correct 60, wrong_result 65 |
| composer-2.5 | C2 | off | 125 | 44.0 | 4045 | 9134 | 0.7483 | 0.01361 | correct 55, execution_error 1, no_sql 1, wrong_result 68 |
| composer-2.5 | C4s | off | 125 | 46.4 | 4409 | 9493 | 1.0654 | 0.01837 | correct 58, execution_error 1, wrong_result 66 |
| composer-2.5 | C4w | off | 125 | 45.6 | 4702 | 14456 | 0.9989 | 0.01752 | correct 57, wrong_result 68 |
| gpt-6-luna | C1 | off | 125 | 37.6 | 3054.0 | 4910 | 0.0379 | 0.00081 | correct 47, provider_error 17, wrong_result 61 |
| gpt-6-luna | C2 | off | 125 | 45.6 | 2858 | 5005 | 0.0639 | 0.00112 | correct 57, provider_error 16, wrong_result 52 |
| gpt-6-luna | C4s | off | 125 | 38.4 | 2919 | 5339 | 0.118 | 0.00246 | correct 48, execution_error 1, provider_error 14, timeout 1, wrong_result 61 |
| gpt-6-luna | C4w | off | 125 | 37.6 | 3049 | 5166 | 0.0975 | 0.00207 | correct 47, provider_error 20, timeout 1, wrong_result 57 |
