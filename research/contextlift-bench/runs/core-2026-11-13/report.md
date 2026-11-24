# Run core-2026-11-13

| Model | Arm | Evidence | n | EX % | Median ms | p90 ms | Cost $ | $ / correct | Outcomes |
|---|---|---|---|---|---|---|---|---|---|
| claude-haiku-5-5 | C0 | off | 125 | 53.6 | 1537 | 2922 | 0.0366 | 0.00055 | correct 67, wrong_result 58 |
| claude-haiku-5-5 | C0 | on | 125 | 67.2 | 1305 | 2004 | 0.0351 | 0.00042 | correct 84, wrong_result 41 |
| claude-haiku-5-5 | C1 | off | 125 | 56.8 | 1349 | 2096 | 0.0628 | 0.00088 | correct 71, execution_error 1, provider_error 2, wrong_result 51 |
| claude-haiku-5-5 | C1 | on | 125 | 70.4 | 1358.5 | 1989 | 0.0637 | 0.00072 | correct 88, provider_error 1, wrong_result 36 |
| claude-haiku-5-5 | C2 | off | 125 | 54.4 | 1461 | 2433 | 0.1099 | 0.00162 | correct 68, execution_error 1, wrong_result 56 |
| claude-haiku-5-5 | C2 | on | 125 | 68.0 | 1395.0 | 2471 | 0.1086 | 0.00128 | correct 85, execution_error 1, provider_error 1, wrong_result 38 |
| claude-haiku-5-5 | C2m | off | 125 | 60.0 | 1442.5 | 2124 | 0.0636 | 0.00085 | correct 75, provider_error 1, wrong_result 49 |
| claude-haiku-5-5 | C2m | on | 125 | 68.0 | 1344.0 | 1899 | 0.0632 | 0.00074 | correct 85, provider_error 1, wrong_result 39 |
| claude-haiku-5-5 | C3 | off | 125 | 55.2 | 1574 | 2472 | 0.2963 | 0.00429 | correct 69, syntax_error 1, wrong_result 55 |
| claude-haiku-5-5 | C3 | on | 125 | 67.2 | 1539 | 2033 | 0.2957 | 0.00352 | correct 84, execution_error 1, wrong_result 40 |
| claude-haiku-5-5 | C3m | off | 125 | 58.4 | 1310 | 1971 | 0.0635 | 0.00087 | correct 73, wrong_result 52 |
| claude-haiku-5-5 | C3m | on | 125 | 68.8 | 1262 | 1888 | 0.0637 | 0.00074 | correct 86, wrong_result 39 |
| claude-haiku-5-5 | C4 | off | 125 | 51.2 | 1506 | 2212 | 0.2682 | 0.00419 | correct 64, syntax_error 1, wrong_result 60 |
| claude-haiku-5-5 | C4 | on | 125 | 61.6 | 1506 | 2127 | 0.2668 | 0.00347 | correct 77, wrong_result 48 |
| claude-haiku-5-5 | C4m | off | 125 | 50.4 | 1490 | 2592 | 0.0709 | 0.00113 | correct 63, execution_error 1, wrong_result 61 |
| claude-haiku-5-5 | C4m | on | 125 | 63.2 | 1363.0 | 2079 | 0.0687 | 0.00087 | correct 79, provider_error 1, wrong_result 45 |
| composer-2.5 | C0 | off | 125 | 48.0 | 4907 | 12930 | 0.5193 | 0.00866 | correct 60, execution_error 1, wrong_result 64 |
| composer-2.5 | C0 | on | 125 | 62.4 | 3951 | 9476 | 0.4298 | 0.00551 | correct 78, wrong_result 47 |
| composer-2.5 | C1 | off | 125 | 52.8 | 4132 | 9269 | 0.5463 | 0.00828 | correct 66, timeout 1, wrong_result 58 |
| composer-2.5 | C1 | on | 125 | 64.8 | 3438 | 11361 | 0.5189 | 0.00641 | correct 81, timeout 1, wrong_result 43 |
| composer-2.5 | C2 | off | 125 | 59.2 | 4415 | 9885 | 0.7402 | 0.01 | correct 74, wrong_result 51 |
| composer-2.5 | C2 | on | 125 | 64.8 | 3693 | 9560 | 0.7097 | 0.00876 | correct 81, wrong_result 44 |
| composer-2.5 | C2m | off | 125 | 53.6 | 4522 | 9871 | 0.5381 | 0.00803 | correct 67, timeout 1, wrong_result 57 |
| composer-2.5 | C2m | on | 125 | 63.2 | 3545 | 7502 | 0.52 | 0.00658 | correct 79, wrong_result 46 |
| composer-2.5 | C3 | off | 125 | 55.2 | 4509 | 10382 | 1.2577 | 0.01823 | correct 69, timeout 1, wrong_result 55 |
| composer-2.5 | C3 | on | 125 | 62.4 | 4344 | 10181 | 1.2299 | 0.01577 | correct 78, syntax_error 1, wrong_result 46 |
| composer-2.5 | C3m | off | 125 | 57.6 | 4307 | 11920 | 0.5581 | 0.00775 | correct 72, syntax_error 1, wrong_result 52 |
| composer-2.5 | C3m | on | 125 | 64.0 | 3869 | 8405 | 0.5136 | 0.00642 | correct 80, wrong_result 45 |
| composer-2.5 | C4 | off | 125 | 46.4 | 5351 | 12594 | 1.2098 | 0.02086 | correct 58, execution_error 2, no_sql 1, wrong_result 64 |
| composer-2.5 | C4 | on | 125 | 63.2 | 4500 | 10515 | 1.1515 | 0.01458 | correct 79, execution_error 1, wrong_result 45 |
| composer-2.5 | C4m | off | 125 | 45.6 | 4809 | 11889 | 0.6416 | 0.01126 | correct 57, syntax_error 1, wrong_result 67 |
| composer-2.5 | C4m | on | 125 | 65.6 | 4245 | 10154 | 0.5409 | 0.0066 | correct 82, wrong_result 43 |
| gpt-6-luna | C0 | off | 125 | 46.4 | 2756 | 4120 | 0.0256 | 0.00044 | correct 58, wrong_result 67 |
| gpt-6-luna | C0 | on | 125 | 63.2 | 2021 | 3472 | 0.0227 | 0.00029 | correct 79, wrong_result 46 |
| gpt-6-luna | C1 | off | 125 | 53.6 | 2211 | 3691 | 0.0433 | 0.00065 | correct 67, wrong_result 58 |
| gpt-6-luna | C1 | on | 125 | 64.0 | 1853 | 3502 | 0.0419 | 0.00052 | correct 80, wrong_result 45 |
| gpt-6-luna | C2 | off | 125 | 56.0 | 2003 | 3537 | 0.0739 | 0.00106 | correct 70, wrong_result 55 |
| gpt-6-luna | C2 | on | 125 | 64.0 | 1629 | 3552 | 0.0727 | 0.00091 | correct 80, wrong_result 45 |
| gpt-6-luna | C2m | off | 125 | 56.8 | 2257 | 3910 | 0.0417 | 0.00059 | correct 71, timeout 2, wrong_result 52 |
| gpt-6-luna | C2m | on | 125 | 64.8 | 1868 | 3303 | 0.0405 | 0.0005 | correct 81, wrong_result 44 |
| gpt-6-luna | C3 | off | 125 | 53.6 | 2332 | 3865 | 0.1783 | 0.00266 | correct 67, execution_error 1, timeout 2, wrong_result 55 |
| gpt-6-luna | C3 | on | 125 | 56.8 | 1818 | 3796 | 0.1768 | 0.00249 | correct 71, timeout 1, wrong_result 53 |
| gpt-6-luna | C3m | off | 125 | 56.8 | 2270 | 3895 | 0.041 | 0.00058 | correct 71, wrong_result 54 |
| gpt-6-luna | C3m | on | 125 | 64.0 | 1803 | 3510 | 0.0407 | 0.00051 | correct 80, timeout 1, wrong_result 44 |
| gpt-6-luna | C4 | off | 125 | 44.0 | 2563 | 4324 | 0.159 | 0.00289 | correct 55, timeout 1, wrong_result 69 |
| gpt-6-luna | C4 | on | 125 | 58.4 | 1874 | 3912 | 0.1559 | 0.00214 | correct 73, wrong_result 52 |
| gpt-6-luna | C4m | off | 125 | 41.6 | 2888 | 4311 | 0.0467 | 0.0009 | correct 52, wrong_result 73 |
| gpt-6-luna | C4m | on | 125 | 59.2 | 2432 | 3548 | 0.0444 | 0.0006 | correct 74, timeout 1, wrong_result 50 |
