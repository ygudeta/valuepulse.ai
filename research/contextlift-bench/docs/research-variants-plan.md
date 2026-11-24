# Deep research: certified-KPI catalog vs legacy planner (pre-registered Nov 14, 2026, before the run)

**Change under test (ValuePulse research mode):** the planner sees every column (it used to see none for these
products), short value meanings for categorical columns, certified KPIs first (marked `[certified]`) then the measures
the question mentions (it used to see the first 8 in storage order), and a rule to prefer certified metrics. Certified
KPIs are also attached to the SQL context as business metrics. Both variants use today's SQL steps (lean context).

**Certified KPIs:** simulated steward, question-blind: per table the top 3 validated KPIs by ValuePulse's own score
(`CertifyKpisLive`, marked "ContextLift simulated steward", removable). Known flaw kept as is: it certified a gas
dataset KPI named "Total Electricity Consumption by Month".

**Runs:** R1–R6 × 2 repeats × Haiku 5.5 and GPT-6 Luna × {legacy, certified} = 48 research runs inside ValuePulse,
graded blind as before (two other models, required facts, 0–10).

**Expectation, stated in advance:** certified > legacy by at least 1 point overall (0–10), with R1 (default rate) and
R6 (thrombosis column) improving most. A null result is reported as such.
