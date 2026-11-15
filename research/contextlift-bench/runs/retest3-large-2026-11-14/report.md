# Run retest3-large-2026-11-14

| Model | Arm | Evidence | n | EX % | Median ms | p90 ms | Cost $ | $ / correct | Outcomes |
|---|---|---|---|---|---|---|---|---|---|
| claude-sonnet-5-5 | C0 | off | 125 | 65.6 | 1842 | 2279 | 0.6075 | 0.00741 | correct 82, provider_error 10, wrong_result 33 |
| claude-sonnet-5-5 | C1 | off | 125 | 68.8 | 1856 | 2199 | 1.121 | 0.01304 | correct 86, provider_error 12, wrong_result 27 |
| claude-sonnet-5-5 | C2 | off | 125 | 68.0 | 1873.5 | 2279 | 2.067 | 0.02432 | correct 85, provider_error 5, wrong_result 35 |
| claude-sonnet-5-5 | C4c | off | 125 | 60.8 | 2167.5 | 2540 | 6.3586 | 0.08367 | correct 76, provider_error 9, wrong_result 40 |
| claude-sonnet-5-5 | C4l | off | 125 | 63.2 | 2041 | 2407 | 4.8454 | 0.06133 | correct 79, provider_error 12, wrong_result 34 |
| gpt-6.1-sol | C0 | off | 125 | 56.8 | 2487 | 4706 | 0.3868 | 0.00545 | correct 71, timeout 2, wrong_result 52 |
| gpt-6.1-sol | C1 | off | 125 | 60.8 | 2507 | 4349 | 0.7852 | 0.01033 | correct 76, timeout 2, wrong_result 47 |
| gpt-6.1-sol | C2 | off | 125 | 60.8 | 2464 | 3937 | 1.4182 | 0.01866 | correct 76, timeout 1, wrong_result 48 |
| gpt-6.1-sol | C4c | off | 125 | 55.2 | 2696 | 5142 | 4.2205 | 0.06117 | correct 69, timeout 2, wrong_result 54 |
| gpt-6.1-sol | C4l | off | 125 | 56.8 | 2671 | 4562 | 3.3017 | 0.0465 | correct 71, timeout 1, wrong_result 53 |
