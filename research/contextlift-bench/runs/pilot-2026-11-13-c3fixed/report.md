# Run pilot-2026-11-13-c3fixed

| Model | Arm | Evidence | n | EX % | Median ms | p90 ms | Cost $ | $ / correct | Outcomes |
|---|---|---|---|---|---|---|---|---|---|
| claude-haiku-5-5 | C3 | off | 45 | 40.0 | 1639 | 3008 | 0.1143 | 0.00635 | correct 18, execution_error 2, timeout 1, wrong_result 24 |
| composer-2.5 | C3 | off | 45 | 53.3 | 4774 | 17422 | 0.5149 | 0.02146 | correct 24, execution_error 2, wrong_result 19 |
| gpt-6-luna | C3 | off | 45 | 35.6 | 2715 | 5093 | 0.0305 | 0.00191 | correct 16, wrong_result 29 |
