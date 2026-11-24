"""Workforce shift scheduling (MIP).

Builds a weekly roster: which employee works which shift on which day, so every store/role/hour has the staff the
demand forecast needs, at the lowest wage cost plus a penalty per understaffed hour.

Rules: one shift per day, weekly hour limits, a maximum number of working days, minimum rest between a closing shift
and the next opening shift, approved time off. Minimum contracted hours are soft (penalised when not met).
Baseline = a greedy "manager's roster": cheapest available people first, each given the shift that covers the most
open hours, store by store and day by day.
"""
from __future__ import annotations

import time
from collections import defaultdict
from datetime import timedelta

import pulp

import rules as R
from core import DatasetSpec, FieldSpec, ObjectiveSpec, ParamSpec, TemplateSpec, Workspace, DataError, kpi, optimize, table, value

SPEC = TemplateSpec(
    id="shift_scheduling",
    name="Shift scheduling",
    category="Workforce",
    problem="MIP",
    icon="calendar",
    description="Build the weekly roster that covers forecast staffing demand at every location and hour at the "
                "lowest labor cost, respecting hours limits, rest rules and approved time off.",
    datasets=[
        DatasetSpec("employees", "Employees", "People who can be scheduled.", key="id", hints=["employee", "staff", "worker", "associate"],
                    fields=[FieldSpec("id", "Employee id", "string", hints=["employee_id", "id", "staff_id"]),
                            FieldSpec("name", "Name", "string", False, hints=["full_name", "name", "employee_name"]),
                            FieldSpec("location", "Location", "string", hints=["store_id", "location", "site", "store"]),
                            FieldSpec("role", "Role", "string", hints=["role_code", "role", "job", "position"]),
                            FieldSpec("wage", "Hourly wage", "number", hints=["hourly_wage", "wage", "rate", "pay_rate"]),
                            FieldSpec("max_hours", "Max hours per week", "number", hints=["max_hours_per_week", "max_hours"]),
                            FieldSpec("min_hours", "Min hours per week", "number", False, hints=["min_hours_per_week", "min_hours", "contracted_hours"])]),
        DatasetSpec("shifts", "Shift templates", "The shifts that can be assigned.", key="id", hints=["shift", "template"],
                    fields=[FieldSpec("id", "Shift code", "string", hints=["shift_code", "shift_id", "code", "id"]),
                            FieldSpec("name", "Shift name", "string", False, hints=["shift_name", "name"]),
                            FieldSpec("start_hour", "Start hour", "number", hints=["start_hour", "start"]),
                            FieldSpec("end_hour", "End hour", "number", hints=["end_hour", "end"]),
                            FieldSpec("paid_hours", "Paid hours", "number", False, hints=["paid_hours", "hours", "length"])]),
        DatasetSpec("demand", "Staffing demand", "Staff needed per location, role, date and hour.", hints=["staffing_demand", "demand", "forecast", "requirement"],
                    fields=[FieldSpec("location", "Location", "string", hints=["store_id", "location", "site"]),
                            FieldSpec("role", "Role", "string", hints=["role_code", "role"]),
                            FieldSpec("date", "Date", "date", hints=["demand_date", "date", "day"]),
                            FieldSpec("hour", "Hour of day", "integer", hints=["hour_of_day", "hour"]),
                            FieldSpec("required", "Staff required", "number", hints=["required_staff", "required", "headcount"])]),
        DatasetSpec("time_off", "Time off", "Approved days off.", required=False, hints=["time_off", "leave", "absence", "pto"],
                    refs={"employee": "employees.id"},
                    fields=[FieldSpec("employee", "Employee", "string", hints=["employee_id", "employee"]),
                            FieldSpec("date", "Date", "date", hints=["request_date", "date", "day"]),
                            FieldSpec("status", "Status", "string", False, hints=["status"])]),
        DatasetSpec("policy", "Labor policy", "Scheduling rules (first row is used).", required=False, hints=["policy", "labor", "rule"],
                    fields=[FieldSpec("understaff_penalty", "Understaffed hour penalty", "number", False, hints=["understaff_penalty_per_hour", "understaff_penalty"]),
                            FieldSpec("min_rest", "Minimum rest (hours)", "number", False, hints=["min_rest_hours", "min_rest"]),
                            FieldSpec("max_days", "Max days per week", "integer", False, hints=["max_days_per_week", "max_days"]),
                            FieldSpec("min_hours_penalty", "Min-hours shortfall penalty", "number", False, hints=["min_hours_shortfall_penalty"])]),
    ],
    params=[
        ParamSpec("understaff_penalty", "Penalty per understaffed hour", "number", 45.0, "$", "Lost sales and service cost of one missing person for one hour.", 0, source="policy.understaff_penalty"),
        ParamSpec("min_hours_penalty", "Penalty per hour below contract", "number", 10.0, "$", "Cost of scheduling someone under their minimum hours.", 0, source="policy.min_hours_penalty"),
        ParamSpec("min_rest", "Minimum rest between shifts", "number", 11, "h", "", 0, 24, source="policy.min_rest", group="levers"),
        ParamSpec("max_days", "Max working days per week", "integer", 5, "days", "", 1, 7, source="policy.max_days", group="levers"),
        ParamSpec("demand_change_pct", "Demand change", "number", 0, "%", "What-if: scale every staffing requirement.", -50, 100, group="levers"),
        ParamSpec("absent_pct", "Unplanned absence", "number", 0, "%", "What-if: share of employees (cheapest-first excluded deterministically) unavailable all week.", 0, 50, group="levers"),
    ],
    objectives=[
        ObjectiveSpec("total_cost", "Labor cost + understaffing penalty", "min", "$", "Wages plus the penalties below for understaffed hours and hours under contract."),
        ObjectiveSpec("labor_cost", "Labor cost", "min", "$"),
        ObjectiveSpec("understaffed_hours", "Understaffed staff-hours", "min", "staff-hours"),
        ObjectiveSpec("coverage_pct", "Demand covered", "max", "%"),
        ObjectiveSpec("hours_below_contract", "Hours below contract", "min", "hours", "Sum of hours people are scheduled under their minimum."),
        ObjectiveSpec("scheduled_hours", "Scheduled hours", "min", "hours"),
    ],
    rules={"subject": "employees", "kinds": ["max_work_rolling", "min_rest_before_duty", "max_duties_in_window", "max_consecutive_duty_days"]},
)

RULE_KINDS = ("max_work_rolling", "min_rest_before_duty", "max_duties_in_window", "max_consecutive_duty_days")


def _windows(dates, hours):
    """Sliding windows of dates covering `hours` (a week or more = one window over the horizon)."""
    days = max(1, round(float(hours or 168) / 24))
    if not dates:
        return []
    if days >= (dates[-1] - dates[0]).days + 1:
        return [list(dates)]
    return [[d for d in dates if start <= d < start + timedelta(days=days)] for start in dates
            if start + timedelta(days=days - 1) <= dates[-1]]


def run(ws: Workspace, p: dict, opts: dict) -> dict:
    t0 = time.perf_counter()
    warnings: list[str] = []
    rules = [r for r in (opts.get("rules") or []) if r.get("enabled", True)]
    applied = [r for r in rules if r.get("kind") in RULE_KINDS and (r.get("params") or {}).get("limit") is not None]
    for r in rules:
        if r not in applied:
            warnings.append(f"Rule \"{r.get('name')}\" ({r.get('kind')}) is not enforced by shift scheduling.")
    plain = lambda r: not (r.get("params") or {}).get("when")
    hard = lambda k: [r for r in applied if r["kind"] == k and r.get("severity") != "soft" and plain(r)]
    soft = lambda k: [r for r in applied if r["kind"] == k and r.get("severity") == "soft"]
    lim = lambda r: float(r["params"]["limit"])
    replaced = []
    if hard("min_rest_before_duty"):
        p["min_rest"] = max(lim(r) for r in hard("min_rest_before_duty"))
        replaced.append(f"minimum rest {p['min_rest']:g} h")
    weekly_days_rules = [r for r in hard("max_duties_in_window") if float(r["params"].get("windowHours") or 168) >= 168]
    if weekly_days_rules:
        p["max_days"] = int(min(lim(r) for r in weekly_days_rules))
        replaced.append(f"max {p['max_days']} working days per week")
    if not rules:
        warnings.append("No labor rules in the certified ontology: using the Labor policy values (minimum rest, working days). "
                        "Add the labor rule pack under Decision rules to manage them as certified rules.")
    emps = ws.rows("SELECT DISTINCT ON (id) * FROM employees WHERE id IS NOT NULL AND location IS NOT NULL AND role IS NOT NULL ORDER BY id")
    shifts = ws.rows("SELECT DISTINCT ON (id) * FROM shifts WHERE id IS NOT NULL ORDER BY id")
    for s in shifts:
        s["start_hour"] = float(s["start_hour"])
        s["end_hour"] = float(s["end_hour"])
        s["paid_hours"] = float(s["paid_hours"]) if s.get("paid_hours") is not None else s["end_hour"] - s["start_hour"]
    scale = 1 + p["demand_change_pct"] / 100
    dem = ws.rows("SELECT location, role, date, hour, sum(required) AS required FROM demand GROUP BY 1, 2, 3, 4")
    if not dem or not emps or not shifts:
        raise DataError("Employees, shifts and staffing demand are all needed.")
    req = {(d["location"], d["role"], d["date"], int(d["hour"])): max(0, round(float(d["required"]) * scale)) for d in dem}
    dates = sorted({d["date"] for d in dem})
    off = set()
    if ws.has("time_off"):
        for r in ws.rows("SELECT employee, date, status FROM time_off"):
            if (r.get("status") or "approved").lower() in ("approved", "confirmed", "booked"):
                off.add((str(r["employee"]), r["date"]))
    # what-if absence: deterministic, every k-th employee by id
    absent = set()
    if p["absent_pct"] > 0:
        k = max(1, round(100 / p["absent_pct"]))
        absent = {e["id"] for i, e in enumerate(sorted(emps, key=lambda e: str(e["id"]))) if i % k == k - 1}
    for e in emps:
        e["id"] = str(e["id"])
        e["wage"] = float(e["wage"] or 0)
        e["max_hours"] = float(e["max_hours"] or 40)
        e["min_hours"] = float(e["min_hours"] or 0)

    weekly_caps = [lim(r) for r in hard("max_work_rolling") if float(r["params"].get("windowHours") or 168) >= 168]
    if weekly_caps:
        cap = min(weekly_caps)
        for e in emps:
            e["max_hours"] = min(e["max_hours"], cap)
        replaced.append(f"max {cap:g} h per week")

    def covers(s, h):
        return s["start_hour"] <= h < s["end_hour"]

    def rest_conflict(s1, s2):
        return (24 - s1["end_hour"] + s2["start_hour"]) < p["min_rest"]

    groups = defaultdict(list)
    for e in emps:
        groups[(e["location"], e["role"])].append(e)
    # ---------------- model
    prob = pulp.LpProblem("shift_scheduling", pulp.LpMinimize)
    x = {}
    for e in emps:
        if e["id"] in absent:
            continue
        for d in dates:
            if (e["id"], d) in off:
                continue
            for s in shifts:
                x[(e["id"], d, s["id"])] = pulp.LpVariable(f"x_{len(x)}", cat="Binary")
    under = {k: pulp.LpVariable(f"u_{i}", lowBound=0) for i, k in enumerate(req) if req[k] > 0}
    short = {e["id"]: pulp.LpVariable(f"short_{i}", lowBound=0) for i, e in enumerate(emps) if e["min_hours"] > 0 and e["id"] not in absent}
    sh = {s["id"]: s for s in shifts}
    for e in emps:
        mine = [(d, sid, v) for (eid, d, sid), v in x.items() if eid == e["id"]]
        if not mine:
            continue
        for d in dates:
            day = [v for dd, sid, v in mine if dd == d]
            if len(day) > 1:
                prob += pulp.lpSum(day) <= 1
        hours = pulp.lpSum(sh[sid]["paid_hours"] * v for d, sid, v in mine)
        prob += hours <= e["max_hours"]
        if e["id"] in short:
            prob += hours + short[e["id"]] >= e["min_hours"]
        prob += pulp.lpSum(v for d, sid, v in mine) <= p["max_days"]
        for d in dates:
            nd = d + timedelta(days=1)
            for s1 in shifts:
                for s2 in shifts:
                    if rest_conflict(s1, s2) and (e["id"], d, s1["id"]) in x and (e["id"], nd, s2["id"]) in x:
                        prob += x[(e["id"], d, s1["id"])] + x[(e["id"], nd, s2["id"])] <= 1
    # ---------------- ontology rules
    penalties = []  # (rule, expression)
    emp_by = {e["id"]: e for e in emps}
    by_emp = defaultdict(list)
    for (eid, d, sid), v in x.items():
        by_emp[eid].append((d, sid, v))
    for r in applied:
        k, L, is_soft = r["kind"], lim(r), r.get("severity") == "soft"
        pen = float(r.get("penalty") or 0)
        for eid, mine in by_emp.items():
            if not R.matches(r, emp_by[eid]):
                continue
            if k in ("max_work_rolling", "max_duties_in_window", "max_consecutive_duty_days"):
                wins = _windows(dates, (L + 1) * 24 if k == "max_consecutive_duty_days" else r["params"].get("windowHours"))
                for i, win in enumerate(wins):
                    inside = [(sid, v) for d, sid, v in mine if d in win]
                    if not inside:
                        continue
                    amount = pulp.lpSum((sh[sid]["paid_hours"] if k == "max_work_rolling" else 1) * v for sid, v in inside)
                    if is_soft:
                        over = pulp.LpVariable(f"over_{len(penalties)}", lowBound=0)
                        prob += over >= amount - L
                        penalties.append((r, over, pen))
                    else:
                        prob += amount <= L
            elif k == "min_rest_before_duty" and not is_soft and not plain(r):
                for d in dates:
                    nd = d + timedelta(days=1)
                    for s1 in shifts:
                        for s2 in shifts:
                            if (24 - s1["end_hour"] + s2["start_hour"]) < L and (eid, d, s1["id"]) in x and (eid, nd, s2["id"]) in x:
                                prob += x[(eid, d, s1["id"])] + x[(eid, nd, s2["id"])] <= 1
            elif k == "min_rest_before_duty" and is_soft:
                for d in dates:
                    nd = d + timedelta(days=1)
                    for s1 in shifts:
                        for s2 in shifts:
                            if (24 - s1["end_hour"] + s2["start_hour"]) < L and (eid, d, s1["id"]) in x and (eid, nd, s2["id"]) in x:
                                viol = pulp.LpVariable(f"rest_{len(penalties)}", lowBound=0)
                                prob += viol >= x[(eid, d, s1["id"])] + x[(eid, nd, s2["id"])] - 1
                                penalties.append((r, viol, pen))
    penalty_e = pulp.lpSum(pen * v for _, v, pen in penalties)

    for (loc, role, d, h), r in req.items():
        if r <= 0:
            continue
        cov = [x[(e["id"], d, s["id"])] for e in groups.get((loc, role), []) for s in shifts
               if covers(s, h) and (e["id"], d, s["id"]) in x]
        prob += pulp.lpSum(cov) + under[(loc, role, d, h)] >= r
    wage = {e["id"]: e["wage"] for e in emps}
    labor_e = pulp.lpSum(wage[eid] * sh[sid]["paid_hours"] * v for (eid, d, sid), v in x.items())
    under_e = pulp.lpSum(under.values())
    short_e = pulp.lpSum(short.values())
    total_req_hours = sum(r for r in req.values() if r > 0) or 1
    terms = {
        "total_cost": labor_e + p["understaff_penalty"] * under_e + p["min_hours_penalty"] * short_e + penalty_e,
        "labor_cost": labor_e,
        "understaffed_hours": under_e,
        "coverage_pct": 100.0 - (100.0 / total_req_hours) * under_e,
        "hours_below_contract": short_e,
        "scheduled_hours": pulp.lpSum(sh[sid]["paid_hours"] * v for (eid, d, sid), v in x.items()),
    }
    build_ms = (time.perf_counter() - t0) * 1000
    stats, objective = optimize(prob, SPEC, terms, opts.get("objective"), float(opts.get("timeLimit", 30)),
                                float(opts.get("gapRel", 0.01)), mip=True)
    if stats.get("failedStep") or pulp.value(prob.objective) is None:
        why = "the targets can't all be met" if objective["targets"] else "no roster exists"
        return {"stats": stats, "objectiveReport": objective,
                "warnings": warnings + [f"The solver stopped at \"{stats.get('failedStep', 'the objective')}\": {why}. Loosen a target or a lever."]}
    opt_assign = {(eid, d): sid for (eid, d, sid), v in x.items() if value(v) > 0.5}
    base_assign = greedy(emps, shifts, dates, req, off, absent, p, covers, rest_conflict)
    O = evaluate(opt_assign, emps, sh, req, p, covers)
    B = evaluate(base_assign, emps, sh, req, p, covers)
    O_rules = rule_report(applied, opt_assign, emps, sh, dates, lim)
    B_rules = rule_report(applied, base_assign, emps, sh, dates, lim)
    O["total"] += O_rules["cost"]
    B["total"] += B_rules["cost"]
    total_req = sum(req.values())
    kpis = [
        kpi("total_cost", "Labor cost + understaffing penalty", B["total"], O["total"], "$", fmt="currency"),
        kpi("labor_cost", "Labor cost", B["labor"], O["labor"], "$", fmt="currency", better="neutral"),
        kpi("understaffed_hours", "Understaffed staff-hours", B["under"], O["under"]),
        kpi("coverage", "Demand covered", 100 * (1 - B["under"] / total_req) if total_req else None,
            100 * (1 - O["under"] / total_req) if total_req else None, "%", better="higher", fmt="percent"),
        kpi("overstaffed_hours", "Overstaffed staff-hours", B["over"], O["over"]),
        kpi("below_min", "People below contracted hours", B["below_min"], O["below_min"]),
    ]
    names = {e["id"]: e.get("name") or e["id"] for e in emps}
    roster = []
    for (eid, d), sid in sorted(opt_assign.items(), key=lambda kv: (kv[0][1], kv[0][0])):
        e = next(e for e in emps if e["id"] == eid)
        s = sh[sid]
        roster.append({"date": d.isoformat(), "location": e["location"], "role": e["role"], "employee": names[eid],
                       "shift": s.get("name") or sid, "start": f"{int(s['start_hour']):02d}:00", "end": f"{int(s['end_hour']):02d}:00",
                       "hours": s["paid_hours"], "cost": round(e["wage"] * s["paid_hours"], 2),
                       "baseline_shift": (sh[base_assign[(eid, d)]].get("name") if (eid, d) in base_assign else "Off")})
    people = []
    for e in emps:
        oh = sum(sh[sid]["paid_hours"] for (eid, d), sid in opt_assign.items() if eid == e["id"])
        bh = sum(sh[sid]["paid_hours"] for (eid, d), sid in base_assign.items() if eid == e["id"])
        people.append({"employee": names[e["id"]], "location": e["location"], "role": e["role"], "wage": e["wage"],
                       "min_hours": e["min_hours"], "max_hours": e["max_hours"], "baseline_hours": bh, "optimized_hours": oh,
                       "days": sum(1 for (eid, d) in opt_assign if eid == e["id"]),
                       "status": "Absent (what-if)" if e["id"] in absent else ""})
    gaps = []
    for (loc, role, d, h), r in sorted(req.items()):
        og = O["gap"].get((loc, role, d, h), 0)
        bg = B["gap"].get((loc, role, d, h), 0)
        if og > 0 or bg > 0:
            gaps.append({"location": loc, "role": role, "date": d.isoformat(), "hour": f"{h:02d}:00", "required": r,
                         "baseline_short": bg, "optimized_short": og})
    # coverage chart: per location & date, required vs scheduled staff-hours
    cats, req_s, base_s, opt_s = [], [], [], []
    for loc in sorted({k[0] for k in req}):
        for d in dates:
            cats.append(f"{loc} {d:%a %d}")
            req_s.append(sum(r for (l, ro, dd, h), r in req.items() if l == loc and dd == d))
            base_s.append(B["sched_by"].get((loc, d), 0))
            opt_s.append(O["sched_by"].get((loc, d), 0))
    insights = []
    if B["total"] > O["total"]:
        insights.append(f"The optimized roster costs ${O['total']:,.0f} against ${B['total']:,.0f} for the greedy roster "
                        f"(${B['total'] - O['total']:,.0f} less, labor plus understaffing).")
    insights.append(f"Understaffed staff-hours drop from {B['under']:,} to {O['under']:,} "
                    f"({100 * (1 - O['under'] / total_req):.1f}% of demand covered)." if total_req else "")
    worst = sorted(gaps, key=lambda g: -g["optimized_short"])[:1]
    if worst and worst[0]["optimized_short"] > 0:
        g = worst[0]
        insights.append(f"Hardest hour to staff: {g['location']} {g['role'].lower()} on {g['date']} at {g['hour']} "
                        f"({g['optimized_short']} short): consider extra part-time hours.")
    if absent:
        insights.append(f"What-if: {len(absent)} employees unavailable all week.")
    if replaced:
        insights.append("Certified ontology rules set " + ", ".join(replaced) + " (instead of the Labor policy values).")
    for r in applied:
        src = (r.get("params") or {}).get("limitSource")
        if src:
            insights.append(f"\"{r['name']}\" takes its limit ({lim(r):g}) from {src}.")
    rule_rows = [{"rule": r.get("name") + (f" (when {R.describe_when(r)})" if R.describe_when(r) else ""), "citation": r.get("citation") or "", "limit": f"{lim(r):g} {(r.get('params') or {}).get('unit') or ''}".strip()
                  + (f" in {float(r['params']['windowHours']):g} h" if (r.get("params") or {}).get("windowHours") else ""),
                  "source": (r.get("params") or {}).get("limitSource") or "Typed in the rule",
                  "severity": r.get("severity") or "hard",
                  "at_limit": O_rules["at_limit"].get(r["id"], 0), "baseline_over": B_rules["over"].get(r["id"], 0),
                  "optimized_over": O_rules["over"].get(r["id"], 0)} for r in applied]
    return {
        "kpis": kpis,
        "tables": [
            table("roster", "Roster", [("date", "Date", "date"), ("location", "Location", "string"), ("role", "Role", "string"),
                                       ("employee", "Employee", "string"), ("shift", "Shift", "string"), ("start", "Start", "string"),
                                       ("end", "End", "string"), ("hours", "Hours", "number"), ("cost", "Cost", "currency"),
                                       ("baseline_shift", "Greedy roster", "string")], roster),
            table("gaps", "Understaffed hours", [("location", "Location", "string"), ("role", "Role", "string"), ("date", "Date", "date"),
                                                 ("hour", "Hour", "string"), ("required", "Required", "integer"),
                                                 ("baseline_short", "Greedy: short", "integer"), ("optimized_short", "Optimized: short", "integer")], gaps),
            table("people", "Hours per employee", [("employee", "Employee", "string"), ("location", "Location", "string"), ("role", "Role", "string"),
                                                   ("wage", "Wage", "currency"), ("min_hours", "Min h", "number"), ("max_hours", "Max h", "number"),
                                                   ("baseline_hours", "Greedy h", "number"), ("optimized_hours", "Optimized h", "number"),
                                                   ("days", "Days", "integer"), ("status", "Note", "string")], people),
        ] + ([table("rules", "Ontology rules applied", [("rule", "Rule", "string"), ("citation", "Citation", "string"), ("limit", "Limit", "string"),
                                                         ("source", "Limit from", "string"), ("severity", "Severity", "string"),
                                                         ("at_limit", "Employees at the limit", "integer"), ("baseline_over", "Greedy: over (soft)", "number"),
                                                         ("optimized_over", "Optimized: over (soft)", "number")], rule_rows,
                     note="Rules come from the product's certified ontology. Hard rules are never broken; soft rules cost their penalty per unit over the limit.")]
             if applied else []),
        "charts": [{"kind": "bars", "key": "coverage", "title": "Staff-hours needed vs scheduled", "unit": "staff-hours",
                    "categories": cats,
                    "series": [{"name": "Required", "values": req_s, "role": "reference"},
                               {"name": "Greedy roster", "values": base_s, "role": "baseline"},
                               {"name": "Optimized", "values": opt_s, "role": "optimized"}]}],
        "insights": [i for i in insights if i],
        "warnings": warnings,
        "objective": {"baseline": B["total"], "optimized": O["total"], "unit": "$", "sense": "min", "label": "Weekly labor cost + penalty"},
        "stats": {**stats, "buildMs": round(build_ms, 1)},
        "objectiveReport": objective,
    }


def rule_report(applied, assign, emps, sh, dates, lim):
    """Per rule: employees exactly at a hard limit, units over a soft limit, and the soft penalty cost."""
    at_limit, over, cost = defaultdict(int), defaultdict(float), 0.0
    for r in applied:
        k, L = r["kind"], lim(r)
        for e in emps:
            if not R.matches(r, e):
                continue
            mine = {d: sid for (eid, d), sid in assign.items() if eid == e["id"]}
            if not mine:
                continue
            worst = 0.0
            if k in ("max_work_rolling", "max_duties_in_window", "max_consecutive_duty_days"):
                for win in _windows(dates, (L + 1) * 24 if k == "max_consecutive_duty_days" else r["params"].get("windowHours")):
                    amt = sum((sh[mine[d]]["paid_hours"] if k == "max_work_rolling" else 1) for d in win if d in mine)
                    worst = max(worst, amt)
                    if r.get("severity") == "soft" and amt > L:
                        over[r["id"]] += amt - L
                        cost += float(r.get("penalty") or 0) * (amt - L)
            elif k == "min_rest_before_duty":
                for d, sid in mine.items():
                    nd = d + timedelta(days=1)
                    if nd in mine:
                        rest = 24 - sh[sid]["end_hour"] + sh[mine[nd]]["start_hour"]
                        if rest < L and r.get("severity") == "soft":
                            over[r["id"]] += 1
                            cost += float(r.get("penalty") or 0)
                        worst = max(worst, L if rest <= L else 0)
            if worst >= L - 1e-9:
                at_limit[r["id"]] += 1
    return {"at_limit": at_limit, "over": {k: round(v, 2) for k, v in over.items()}, "cost": cost}


def evaluate(assign, emps, sh, req, p, covers):
    e_by = {e["id"]: e for e in emps}
    sched = defaultdict(int)
    labor = 0.0
    hours = defaultdict(float)
    for (eid, d), sid in assign.items():
        e = e_by[eid]
        s = sh[sid]
        labor += e["wage"] * s["paid_hours"]
        hours[eid] += s["paid_hours"]
        for h in range(int(s["start_hour"]), int(s["end_hour"])):
            sched[(e["location"], e["role"], d, h)] += 1
    gap = {}
    under = over = 0
    for k, r in req.items():
        have = sched.get(k, 0)
        gap[k] = max(0, r - have)
        under += gap[k]
        over += max(0, have - r)
    short_h = sum(max(0.0, e["min_hours"] - hours.get(e["id"], 0)) for e in emps)
    below = sum(1 for e in emps if e["min_hours"] and hours.get(e["id"], 0) < e["min_hours"])
    sched_by = defaultdict(int)
    for (loc, role, d, h), n in sched.items():
        if (loc, role, d, h) in req:
            sched_by[(loc, d)] += min(n, n)
    total = labor + p["understaff_penalty"] * under + p["min_hours_penalty"] * short_h
    return {"labor": labor, "under": under, "over": over, "total": total, "gap": gap, "below_min": below, "sched_by": sched_by}


def greedy(emps, shifts, dates, req, off, absent, p, covers, rest_conflict):
    """Manager-style roster: cheapest first; each person gets the shift covering the most open demand that day."""
    assign = {}
    hours = defaultdict(float)
    days = defaultdict(int)
    open_need = dict(req)
    for d in dates:
        for e in sorted(emps, key=lambda e: (e["wage"], e["id"])):
            if e["id"] in absent or (e["id"], d) in off or days[e["id"]] >= p["max_days"]:
                continue
            prev = assign.get((e["id"], d - timedelta(days=1)))
            best, best_gain = None, 0
            for s in shifts:
                if hours[e["id"]] + s["paid_hours"] > e["max_hours"]:
                    continue
                if prev and rest_conflict(next(x for x in shifts if x["id"] == prev), s):
                    continue
                gain = sum(1 for h in range(int(s["start_hour"]), int(s["end_hour"]))
                           if open_need.get((e["location"], e["role"], d, h), 0) > 0)
                if gain > best_gain:
                    best, best_gain = s, gain
            if best and best_gain >= max(2, best["paid_hours"] / 2):
                assign[(e["id"], d)] = best["id"]
                hours[e["id"]] += best["paid_hours"]
                days[e["id"]] += 1
                for h in range(int(best["start_hour"]), int(best["end_hour"])):
                    k = (e["location"], e["role"], d, h)
                    if open_need.get(k, 0) > 0:
                        open_need[k] -= 1
    return assign
