# DecisionIQ explains the plan: sensitivity, trade-off curve and why no plan exists

## User need
A planner wants to know which limit is worth changing and how two goals (cost and service) trade off. The manager who approves the plan wants to know, when there is no plan, which rules conflict and what to relax at what cost, instead of seeing "infeasible".

Critical user journeys with screens and the user-flow diagram: `.factory/cuj/cuj.md`.

## Journey
1. Open DecisionIQ, a scenario with a finished run (demo scenario), and the run's detail.
2. **What moves the result**: choose limits and a step (default 10%); start. Each numeric limit is solved again one step up and one step down with the existing solvers. A chart ranks the effect on the objective, largest first. Clicking a bar opens the run behind it.
3. **Trade-off**: choose two goals (cost and service) and the number of plans; start. The plans appear as points on a curve. Pick a point; "Save as scenario" creates a scenario with that plan.
4. **Infeasible run** (a deliberately infeasible `factory-test` copy): the run shows the smallest set of conflicting rules in plain words and suggested relaxations, each with its cost in the scenario's own unit. "Try this" creates a copy of the scenario with that relaxation applied and solves it. The original scenario and its runs are unchanged.
5. Every explain job has a cap on the number of solver runs and on total time, shows progress (runs done of planned, time used), and can be cancelled. Results that stopped early (cap, time or cancel) are labelled "approximate" wherever shown (chart, curve, saved scenario).

Expected at the end: ranked effect chart, trade-off curve with a saved scenario, and for an infeasible run the conflict and relaxation list with a working "Try this".

## How this beats the market
1. The chart comes from real re-runs at a visible step, and each bar opens the run it came from, so chart numbers are the run numbers.
2. The trade-off is a curve of real, individually stored plans; picking a point creates a named scenario in one click.
3. Conflicts are named in plain words and each relaxation is priced in the scenario's own units (cost, service), not a technical score.
4. "Try this" always makes a labelled copy, so the original and its approval stay untouched and both can be compared.
5. Runs are capped by count and time, show progress with cancel, and anything stopped early is marked "approximate" everywhere it appears.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1 to A12). All are shown on app slot 1 with the demo scenario plus a `factory-test` infeasible copy.

## Metric
Share of finished runs on which "What moves the result" is opened; share of infeasible runs followed by "Try this"; share of infeasible runs that end with a solved copy within one session.

## Out of scope
Probabilistic simulation; new solver types (only the solvers already in DecisionIQ are used); changing the existing scenario editor or run list beyond adding the explain entry points.

## Risk
none (new read/compute endpoints and screens; the only writes create new scenarios in the user's own product). No auth, access policy, secrets, settings, migrations, CI or deletes. If the build needs a new stored document type, that needs no migration (graph store), but the builder must check and raise a Ruling if it does.
