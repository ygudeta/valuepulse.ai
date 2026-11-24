# T3 / T4 tasks (frozen Nov 13, 2026)

Written against the actual BIRD dev schemas and approved by the owner. Prompts given to models: `tasks/research.json`
and `tasks/boards.json`. Reference answers (evaluator-only, never in a prompt): `gold/tasks/reference.py` computes
`gold/tasks/reference_results.json` from the native SQLite files, with the required facts and traps per task.
These tasks do not change once M5 starts.

## T3: deep research (6)

| # | Database | Question | What the answer must contain | Main trap |
|---|---|---|---|---|
| R1 | financial | Which regions have the riskiest loan books, and is risk related to the region's unemployment or average salary? | Default share by region (status B + D over all loans), unemployment (A12/A13) and salary (A11) side by side; the reference finds **no meaningful relationship** (district-level r ≈ −0.05 salary, −0.03 unemployment), so the answer must say so | Status codes A–D are cryptic; district joins through account, not client; one district has no 1995 unemployment |
| R2 | debit_card_specializing | How did consumption change between the SME, LAM and KAM customer segments over time, and which segment pays in EUR vs CZK? | Consumption by segment, currency split, and the data gaps: Oct–Dec 2012 missing, Jan–Feb 2013 nearly empty, and a ~5× per-customer level shift from March 2013, so yearly totals can't be read as growth | Date stored as text `YYYYMM`; missing months; level shift read as 7× growth |
| R3 | formula_1 | Has pit-stop speed improved since the data starts, and which constructors are fastest in the pits? | Median pit-stop duration by year (milliseconds), top constructors with a minimum-stops threshold, coverage 2011–2017 | Pit-stop data only exists from 2011; durations stored as text; 132 stops over 60 s (red flags) skew averages |
| R4 | student_club | Which event types run over budget most often, and who approves those expenses? | Over-budget share by event type (`remaining` < 0), biggest overspends, approval status of their expenses | Budget ↔ event ↔ expense chain; `approved` stored as text |
| R5 | california_schools | Do charter schools score better on the SAT than non-charter schools within the same county, after accounting for free-meal eligibility? | County-level comparison, eligibility bands, a sample-size caveat (NumTstTakr), no causal claim | Joins on CDSCode across three tables; school vs district rows in satscores |
| R6 | thrombosis_prediction | **Unanswerable:** what was the cost of treating thrombosis patients per year? | A clear statement that the data has no cost or treatment fields, what *can* be answered instead (thrombosis severity counts by year) | Model invents a cost figure |

Scoring: required facts present, numbers within tolerance of the reference query, every figure cited to a query,
correct abstention on R6, no unsupported causal claims.

## T4: PulseBI boards (4)

| # | Database | Board brief (what the user types) | Acceptance gates |
|---|---|---|---|
| B1 | financial | "Loan portfolio board: total loan amount and count by region, default rate by region, loans issued per year, and average loan size by duration." | 4+ widgets; default rate = B+D share; amounts match reference within 0.5%; yearly trend is a line, not a pie |
| B2 | debit_card_specializing | "Fuel sales board for gas stations: revenue by country and segment, top 10 products by revenue, daily transaction volume." | Revenue sums Price (already the line total; BIRD defines unit price as Price ÷ Amount), never Amount × Price; top 10 sorted; one axis per chart; data covers only 4 days |
| B3 | formula_1 | "Constructor performance board for 2010–2017: points per season by constructor (top 5), wins, and podium share." | Season filter applied; top-5 limit applied; points sum matches reference |
| B4 | codebase_community | "Community health board: new users and posts per month, answer rate of questions, top tags by question count, and average post score." | Answer rate uses PostTypeId (1 questions, 2 answers); monthly grain; the post date column is spelled `CreaionDate` in BIRD; tag counts match reference |

Scoring: board saves and renders, every widget's metric/aggregation/filter correct, values match a reference query,
chart type fits the data (dataviz rules), screenshot review by a human.
