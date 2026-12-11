# Run pilot-2026-11-13

| Model | Arm | Evidence | n | EX % | Median ms | p90 ms | Cost $ | $ / correct | Outcomes |
|---|---|---|---|---|---|---|---|---|---|
| claude-haiku-5-5 | C0 | off | 45 | 51.1 | 1408 | 3740 | 0.0158 | 0.00069 | correct 23, wrong_result 22 |
| claude-haiku-5-5 | C1 | off | 45 | 55.6 | 1264 | 2455 | 0.0254 | 0.00102 | correct 25, wrong_result 20 |
| claude-haiku-5-5 | C3 | off | 45 | 42.2 | 1638 | 2749 | 0.1091 | 0.00574 | correct 19, execution_error 2, timeout 1, wrong_result 23 |
| composer-2.5 | C0 | off | 45 | 48.9 | 5032 | 19858 | 0.2327 | 0.01058 | correct 22, wrong_result 23 |
| composer-2.5 | C1 | off | 45 | 44.4 | 4113 | 10890 | 0.2222 | 0.01111 | correct 20, wrong_result 25 |
| composer-2.5 | C3 | off | 45 | 55.6 | 4834 | 9238 | 0.4853 | 0.01941 | correct 25, wrong_result 20 |
| gpt-6-luna | C0 | off | 45 | 35.6 | 2683 | 5782 | 0.0086 | 0.00054 | correct 16, execution_error 1, timeout 1, wrong_result 27 |
| gpt-6-luna | C1 | off | 45 | 42.2 | 2435 | 4113 | 0.0093 | 0.00049 | correct 19, execution_error 1, wrong_result 25 |
| gpt-6-luna | C3 | off | 45 | 40.0 | 2456 | 4946 | 0.0293 | 0.00163 | correct 18, wrong_result 27 |
