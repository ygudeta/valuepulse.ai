"""Crew recovery (MIP, set partitioning over legal duties).

Some pilots can't fly today's planned duties: sick calls, or a planned duty that breaks a rule (not enough rest since
last night). Their seats are open. The plan decides who covers each open seat: a reserve at the station, or a line pilot
who extends their duty with the open legs, or the flight is cancelled.

The duty rules come from the certified ontology (for example the FAA Part 117 pack): every candidate duty is checked
against every enabled rule before the solver sees it, so limits that depend on report time and segment count (Table B)
are applied exactly; illegal duties never reach the model, and the run reports how many each rule removed.

Baseline = a crew scheduler working the open seats in departure order: the first legal reserve at the station takes
the open legs of that duty; otherwise the flight is cancelled.
"""
from __future__ import annotations

import time
from collections import defaultdict
from datetime import datetime, timedelta

import pulp

import rules as R
from core import DatasetSpec, DataError, FieldSpec, ObjectiveSpec, ParamSpec, TemplateSpec, Workspace, kpi, optimize, table, value

SPEC = TemplateSpec(
    id="crew_recovery",
    name="Crew recovery",
    category="Airline",
    problem="MIP",
    icon="users",
    description="Cover the seats of pilots who can't fly today's planned duties with reserves or extended duties, at the "
                "lowest cost and with the fewest cancellations, while every duty respects the crew rules certified in "
                "the ontology (for example FAA Part 117).",
    datasets=[
        DatasetSpec("flights", "Flights", "Today's flights.", key="id", hints=["flight", "leg", "segment"],
                    fields=[FieldSpec("id", "Flight id", "string", hints=["flight_id", "id"]),
                            FieldSpec("number", "Flight number", "string", False, hints=["flight_number", "number"]),
                            FieldSpec("origin", "Origin", "string", hints=["origin_code", "origin", "from"]),
                            FieldSpec("destination", "Destination", "string", hints=["destination_code", "destination", "to"]),
                            FieldSpec("departure", "Departure", "datetime", hints=["scheduled_departure", "departure", "std"]),
                            FieldSpec("arrival", "Arrival", "datetime", hints=["scheduled_arrival", "arrival", "sta"]),
                            FieldSpec("block_minutes", "Block minutes", "number", hints=["block_minutes", "block"]),
                            FieldSpec("tail", "Tail number", "string", hints=["assigned_tail", "tail_number", "tail"]),
                            FieldSpec("passengers", "Booked passengers", "number", False, hints=["booked_passengers", "passengers", "pax"])]),
        DatasetSpec("aircraft", "Aircraft", "Aircraft type of each tail (for qualifications).", key="tail", hints=["aircraft", "fleet", "tail"],
                    fields=[FieldSpec("tail", "Tail number", "string", hints=["tail_number", "tail"]),
                            FieldSpec("type", "Aircraft type", "string", hints=["aircraft_type", "type", "fleet"])]),
        DatasetSpec("crew", "Crew members", "Pilots: line holders and reserves.", key="id", hints=["crew_member", "crew", "pilot"],
                    fields=[FieldSpec("id", "Crew id", "string", hints=["crew_id", "id"]),
                            FieldSpec("name", "Name", "string", False, hints=["full_name", "name"]),
                            FieldSpec("position", "Position (CA/FO)", "string", hints=["position", "seat", "rank"]),
                            FieldSpec("station", "Starting station", "string", hints=["start_station", "current_station", "base_airport"]),
                            FieldSpec("status", "Status (Line/Reserve)", "string", hints=["crew_status", "status"]),
                            FieldSpec("hourly_pay", "Hourly pay", "number", False, hints=["hourly_pay", "pay_rate", "rate"])]),
        DatasetSpec("qualifications", "Qualifications", "Aircraft types each pilot may fly.", hints=["crew_qualification", "qualification", "rating"],
                    refs={"crew": "crew.id"},
                    fields=[FieldSpec("crew", "Crew id", "string", hints=["crew_id"]),
                            FieldSpec("aircraft_type", "Aircraft type", "string", hints=["aircraft_type", "type"]),
                            FieldSpec("valid_until", "Valid until", "date", False, hints=["qualified_until", "valid_until", "expires"])]),
        DatasetSpec("assignments", "Planned assignments", "Who is planned on which flight and seat.", hints=["crew_assignment", "assignment", "pairing"],
                    refs={"flight": "flights.id", "crew": "crew.id"},
                    fields=[FieldSpec("flight", "Flight id", "string", hints=["flight_id"]),
                            FieldSpec("crew", "Crew id", "string", hints=["crew_id"]),
                            FieldSpec("position", "Seat (CA/FO)", "string", hints=["crew_position", "position", "seat"])]),
        DatasetSpec("history", "Duty history", "Past duties, for rest and cumulative limits.", required=False,
                    hints=["crew_duty_history", "duty_history", "history"], refs={"crew": "crew.id"},
                    fields=[FieldSpec("crew", "Crew id", "string", hints=["crew_id"]),
                            FieldSpec("report", "Report time", "datetime", hints=["report_time", "report", "start"]),
                            FieldSpec("release", "Release time", "datetime", hints=["release_time", "release", "end"]),
                            FieldSpec("work_minutes", "Flight minutes", "number", hints=["flight_minutes", "work_minutes", "block_minutes"])]),
        DatasetSpec("unavailability", "Unavailability", "Sick calls and other absences.", required=False,
                    hints=["crew_unavailability", "unavailability", "absence", "sick"], refs={"crew": "crew.id"},
                    fields=[FieldSpec("crew", "Crew id", "string", hints=["crew_id"]),
                            FieldSpec("start", "From", "datetime", hints=["unavailable_from", "from", "start"]),
                            FieldSpec("end", "To", "datetime", hints=["unavailable_to", "to", "end"]),
                            FieldSpec("reason", "Reason", "string", False, hints=["reason"])]),
        DatasetSpec("policy", "Crew recovery policy", "Costs and connection times (first row is used).", required=False,
                    hints=["crew_recovery_policy", "policy"],
                    fields=[FieldSpec("report_minutes", "Report before departure", "number", False, hints=["report_minutes_before", "report_minutes"]),
                            FieldSpec("min_connection", "Min connection", "number", False, hints=["min_connection_minutes"]),
                            FieldSpec("max_connection", "Max connection", "number", False, hints=["max_connection_minutes"]),
                            FieldSpec("reserve_cost", "Reserve call-out cost", "number", False, hints=["reserve_callout_cost"]),
                            FieldSpec("reassign_cost", "Reassignment cost", "number", False, hints=["reassignment_cost"]),
                            FieldSpec("cancel_cost", "Cancellation cost per passenger", "number", False, hints=["cancellation_cost_per_pax"])]),
    ],
    params=[
        ParamSpec("cancel_cost", "Cancellation cost per passenger", "number", 380.0, "$", "Re-accommodation, compensation and lost revenue.", 0, source="policy.cancel_cost"),
        ParamSpec("reserve_cost", "Reserve call-out cost", "number", 450.0, "$", "Cost of calling a reserve pilot out.", 0, source="policy.reserve_cost"),
        ParamSpec("reassign_cost", "Reassignment cost", "number", 250.0, "$", "Cost of changing a line pilot's duty (per added leg).", 0, source="policy.reassign_cost"),
        ParamSpec("report_minutes", "Report before first departure", "number", 60, "min", "Duty starts this long before the first departure.", 0, 180, source="policy.report_minutes", group="levers"),
        ParamSpec("min_connection", "Min connection", "number", 30, "min", "", 0, 180, source="policy.min_connection", group="levers"),
        ParamSpec("max_connection", "Max connection", "number", 240, "min", "", 30, 600, source="policy.max_connection", group="levers"),
        ParamSpec("max_legs", "Max legs per duty considered", "integer", 4, "legs", "Search limit for candidate duties.", 1, 6, group="solver"),
    ],
    objectives=[
        ObjectiveSpec("total_cost", "Cancellation + crew cost", "min", "$", "Cancellations, reserve call-outs, reassignments and extra pay."),
        ObjectiveSpec("cancellations", "Cancelled flights", "min", "flights"),
        ObjectiveSpec("reserves_used", "Reserves called out", "min", "pilots"),
        ObjectiveSpec("duty_changes", "Line duties changed", "min", "duties"),
    ],
    rules={"subject": "crew", "kinds": ["qualification", "max_tasks_in_duty", "max_duty_span", "max_work_in_duty",
                                         "min_rest_before_duty", "max_work_rolling", "min_time_off_in_window",
                                         "max_duties_in_window", "max_consecutive_duty_days"]},
)


def run(ws: Workspace, p: dict, opts: dict) -> dict:
    t0 = time.perf_counter()
    warnings: list[str] = []
    rules = [r for r in (opts.get("rules") or []) if r.get("enabled", True)]
    enforced = [r for r in rules if R.enforced(r)]
    ignored = [r for r in rules if not R.enforced(r)]
    if not enforced:
        warnings.append("No crew rules are defined in the certified ontology, so duties are NOT checked against duty, "
                        "rest or qualification limits. Add a rule pack (for example FAA Part 117) to the ontology.")
    for r in ignored:
        warnings.append(f"Rule \"{r.get('name')}\" ({r.get('kind')}) is not enforced by this template.")

    flights = {str(f["id"]): f for f in ws.rows("SELECT DISTINCT ON (id) * FROM flights WHERE id IS NOT NULL ORDER BY id")}
    types = {str(a["tail"]): a["type"] for a in ws.rows("SELECT tail, type FROM aircraft WHERE tail IS NOT NULL")}
    crew = {str(c["id"]): c for c in ws.rows("SELECT DISTINCT ON (id) * FROM crew WHERE id IS NOT NULL ORDER BY id")}
    if not flights or not crew:
        raise DataError("Flights and crew members are both needed.")
    for f in flights.values():
        f["id"] = str(f["id"])
        f["type"] = types.get(str(f["tail"]))
        f["passengers"] = float(f.get("passengers") or 0)
        f["block_minutes"] = float(f["block_minutes"] or (f["arrival"] - f["departure"]).total_seconds() / 60)
    day = min(f["departure"] for f in flights.values()).date()
    people: dict[str, R.Person] = {cid: R.Person(cid) for cid in crew}
    for q in ws.rows("SELECT crew, aircraft_type, valid_until FROM qualifications"):
        cid = str(q["crew"])
        if cid in people and (q.get("valid_until") is None or q["valid_until"] >= day):
            people[cid].qualifications.add(q["aircraft_type"])
    if ws.has("history"):
        for h in ws.rows("SELECT crew, report, release, work_minutes FROM history WHERE report IS NOT NULL AND release IS NOT NULL"):
            cid = str(h["crew"])
            if cid in people:
                people[cid].history.append((h["report"], h["release"], float(h["work_minutes"] or 0)))
    away = {}
    if ws.has("unavailability"):
        for u in ws.rows("SELECT crew, start, \"end\", reason FROM unavailability"):
            s, e = u["start"], u["end"]
            if s is None or s.date() <= day <= (e or s).date():
                away[str(u["crew"])] = u.get("reason") or "Unavailable"

    planned = defaultdict(list)  # crew -> [(flight, seat)]
    seats = {}  # (flight, seat) -> planned crew
    for a in ws.rows("SELECT flight, crew, position FROM assignments"):
        fid, cid, seat = str(a["flight"]), str(a["crew"]), (a["position"] or "").upper()
        if fid in flights and cid in crew:
            planned[cid].append((fid, seat))
            seats[(fid, seat)] = cid
    for cid in planned:
        planned[cid].sort(key=lambda x: flights[x[0]]["departure"])

    def task(fid):
        f = flights[fid]
        return R.Task(fid, f["departure"], f["arrival"], f["block_minutes"], f["type"])

    def duty(fids):
        return R.Duty([task(f) for f in fids], report_minutes=p["report_minutes"])

    rejected = defaultdict(int)  # rule id -> candidate duties it removed
    broken = defaultdict(list)  # rule id -> planned duties it breaks

    def rules_for(cid, active):
        """The rules whose "applies when" conditions this pilot meets."""
        return [r for r in active if R.matches(r, crew[cid])]

    def legal(cid, fids):
        hard, soft = R.evaluate(rules_for(cid, enforced), duty(fids), people[cid])
        return hard, soft

    # ---------------- open seats
    open_seats: dict[tuple[str, str], str] = {}  # seat -> why
    free: set[str] = set()  # pilots with no (legal) duty today
    keep: dict[str, list[str]] = {}  # pilots who keep their planned duty
    soft_pen = {}
    for cid, c in crew.items():
        mine = [fid for fid, _ in planned.get(cid, [])]
        if cid in away:
            for fid, seat in planned.get(cid, []):
                open_seats[(fid, seat)] = f"{c.get('name') or cid}: {away[cid]}"
            continue
        if not mine:
            free.add(cid)
            continue
        hard, soft = legal(cid, mine)
        if hard:
            for r, why in hard:
                broken[r["id"]].append(f"{c.get('name') or cid}: {why}")
            for fid, seat in planned[cid]:
                open_seats[(fid, seat)] = f"{c.get('name') or cid}: planned duty breaks \"{hard[0][0]['name']}\" ({hard[0][1]})"
            free.add(cid)
        else:
            keep[cid] = mine
    if not open_seats:
        warnings.append("Every planned duty is staffed and legal: nothing to recover.")

    # ---------------- candidate duties
    open_by_origin = defaultdict(list)
    for (fid, seat) in open_seats:
        open_by_origin[(flights[fid]["origin"], seat)].append(fid)
    for k in open_by_origin:
        open_by_origin[k] = sorted(set(open_by_origin[k]), key=lambda f: flights[f]["departure"])

    def chains(station, seat, after, max_len):
        """Sequences of open legs for this seat starting at `station`, departing after `after`."""
        out = []

        def walk(st, t, path):
            if len(path) >= max_len:
                return
            for fid in open_by_origin.get((st, seat), []):
                if fid in path:
                    continue
                dep = flights[fid]["departure"]
                gap = (dep - t).total_seconds() / 60 if t else None
                if t is not None and (gap < p["min_connection"] or gap > p["max_connection"]):
                    continue
                if t is None and after is not None and dep < after:
                    continue
                nxt = path + [fid]
                out.append(nxt)
                walk(flights[fid]["destination"], flights[fid]["arrival"], nxt)

        walk(station, None, [])
        return out

    max_len = int(p["max_legs"])

    def candidates(active):
        """Candidate duties for free pilots (open legs from their station) and line pilots (planned duty + open legs
        after it), each checked against the `active` rules. Returns (legal candidates, duties considered)."""
        out, n = [], 0

        def add(cid, legs, added, kind):
            nonlocal n
            n += 1
            hard, soft = R.evaluate(rules_for(cid, active), duty(legs), people[cid])
            if hard:
                if active is enforced:
                    for r, _ in hard:
                        rejected[r["id"]] += 1
                return
            c = crew[cid]
            pay = float(c.get("hourly_pay") or 0) * sum(flights[f]["block_minutes"] for f in added) / 60
            cost = pay + (p["reserve_cost"] if kind == "reserve" else p["reassign_cost"] * len(added))
            cost += sum(float(r.get("penalty") or 0) * getattr(w, "excess", 1.0) for r, w in soft)
            out.append((cid, legs, added, (c["position"] or "").upper(), cost, kind, [f"{r['name']}: {w}" for r, w in soft]))

        for cid in sorted(free):
            c = crew[cid]
            seat = (c["position"] or "").upper()
            kind = "reserve" if (c.get("status") or "").lower().startswith("res") else "reassigned"
            for ch in chains(c["station"], seat, None, max_len):
                add(cid, ch, ch, kind)
        for cid, mine in sorted(keep.items()):
            c = crew[cid]
            seat = (c["position"] or "").upper()
            last = flights[mine[-1]]
            out.append((cid, mine, [], seat, 0.0, "planned", []))
            for ch in chains(last["destination"], seat, last["arrival"], max(0, max_len - len(mine))):
                gap = (flights[ch[0]]["departure"] - last["arrival"]).total_seconds() / 60
                if p["min_connection"] <= gap <= p["max_connection"]:
                    add(cid, mine + ch, ch, "extended")
        return out, n

    cands, considered = candidates(enforced)
    build_ms = (time.perf_counter() - t0) * 1000

    # ---------------- model
    prob = pulp.LpProblem("crew_recovery", pulp.LpMinimize)
    z = [pulp.LpVariable(f"z_{i}", cat="Binary") for i in range(len(cands))]
    open_flights = sorted({fid for fid, _ in open_seats}, key=lambda f: flights[f]["departure"])
    cancel = {fid: pulp.LpVariable(f"cancel_{i}", cat="Binary") for i, fid in enumerate(open_flights)}
    by_crew = defaultdict(list)
    for i, cd in enumerate(cands):
        by_crew[cd[0]].append(i)
    for cid, idx in by_crew.items():
        if cid in keep:
            prob += pulp.lpSum(z[i] for i in idx) == 1  # a line pilot keeps or extends their duty
        else:
            prob += pulp.lpSum(z[i] for i in idx) <= 1
    covers = defaultdict(list)
    for i, cd in enumerate(cands):
        for fid in cd[2]:
            covers[(fid, cd[3])].append(i)
    for (fid, seat) in open_seats:
        prob += pulp.lpSum(z[i] for i in covers.get((fid, seat), [])) + cancel[fid] == 1
    cancel_cost = pulp.lpSum(p["cancel_cost"] * flights[f]["passengers"] * v for f, v in cancel.items())
    crew_cost = pulp.lpSum(cd[4] * z[i] for i, cd in enumerate(cands))
    terms = {
        "total_cost": cancel_cost + crew_cost,
        "cancellations": pulp.lpSum(cancel.values()),
        "reserves_used": pulp.lpSum(z[i] for i, cd in enumerate(cands) if cd[5] == "reserve"),
        "duty_changes": pulp.lpSum(z[i] for i, cd in enumerate(cands) if cd[5] in ("extended", "reassigned")),
    }
    stats, objective = optimize(prob, SPEC, terms, opts.get("objective"), float(opts.get("timeLimit", 30)),
                                float(opts.get("gapRel", 0.001)), mip=True)
    if stats.get("failedStep") or pulp.value(prob.objective) is None:
        return {"stats": stats, "objectiveReport": objective, "warnings": warnings + ["No crew plan meets the targets."]}
    chosen = [cands[i] for i in range(len(cands)) if value(z[i]) > 0.5]
    O = summarize(chosen, [f for f, v in cancel.items() if value(v) > 0.5], flights, p, open_seats)
    base_chosen, base_cancel = greedy(open_seats, flights, crew, free, cands)
    B = summarize(base_chosen, base_cancel, flights, p, open_seats)
    # what a plan that ignores the rules would do: same scheduler logic, every duty allowed, then checked
    blind_illegal, blind = [], None
    if enforced:
        blind_cands, _ = candidates([])
        b_chosen, b_cancel = greedy(open_seats, flights, crew, free, blind_cands)
        blind = summarize(b_chosen, b_cancel, flights, p, open_seats)
        for cid, legs, added, seat, cost, kind, _ in b_chosen:
            hard, _ = R.evaluate(rules_for(cid, enforced), duty(legs), people[cid])
            if hard:
                blind_illegal.append(f"{crew[cid].get('name') or cid} on {' → '.join(flights[f].get('number') or f for f in legs)}: "
                                     + "; ".join(f"{r['name']} ({w})" for r, w in hard))

    # ---------------- results
    name = lambda cid: crew[cid].get("name") or cid
    plan_rows = []
    for cid, legs, added, seat, cost, kind, notes in sorted(chosen, key=lambda c: flights[c[1][0]]["departure"]):
        if kind == "planned":
            continue
        d = duty(legs)
        lim = next((R._lookup(r.get("params") or {}, d.report, len(legs)) for r in enforced if r["kind"] == "max_duty_span"), None)
        plan_rows.append({"pilot": name(cid), "seat": seat, "action": {"reserve": "Reserve call-out", "extended": "Extend duty",
                                                                       "reassigned": "Reassign"}.get(kind, kind),
                          "flights": " → ".join(flights[f].get("number") or f for f in legs),
                          "covers": ", ".join(flights[f].get("number") or f for f in added),
                          "report": d.report.strftime("%H:%M"), "release": d.release.strftime("%H:%M"),
                          "duty_h": round(d.span_h, 2), "duty_limit_h": lim, "flight_h": round(d.work_h, 2),
                          "cost": round(cost, 2), "notes": "; ".join(notes)})
    seat_rows = []
    o_cover = {(f, cd[3]): cd for cd in chosen for f in cd[2]}
    b_cover = {(f, cd[3]): cd for cd in base_chosen for f in cd[2]}
    for (fid, seat), why in sorted(open_seats.items(), key=lambda kv: (flights[kv[0][0]]["departure"], kv[0][1])):
        f = flights[fid]
        seat_rows.append({"flight": f.get("number") or fid, "route": f"{f['origin']}-{f['destination']}",
                          "departure": f["departure"].strftime("%H:%M"), "seat": seat, "why_open": why,
                          "baseline": name(b_cover[(fid, seat)][0]) if (fid, seat) in b_cover else "Cancelled",
                          "optimized": name(o_cover[(fid, seat)][0]) if (fid, seat) in o_cover else "Cancelled"})
    rule_rows = []
    for r in rules:
        rule_rows.append({"rule": r.get("name") + (f" (when {R.describe_when(r)})" if R.describe_when(r) else ""), "citation": r.get("citation") or "", "kind": R.KINDS.get(r.get("kind"), {}).get("label", r.get("kind")),
                          "limit": R.describe(r), "severity": r.get("severity") or "hard",
                          "enforced": "Yes" if R.enforced(r) else "No (not supported here)",
                          "planned_broken": len(broken.get(r["id"], [])), "candidates_removed": rejected.get(r["id"], 0)})
    kpis = [
        kpi("total_cost", "Cancellation + crew cost", B["total"], O["total"], "$", fmt="currency"),
        kpi("cancellations", "Cancelled flights", B["cancellations"], O["cancellations"]),
        kpi("passengers", "Passengers on cancelled flights", B["pax"], O["pax"]),
        kpi("reserves", "Reserves called out", B["reserves"], O["reserves"], better="neutral"),
        kpi("changes", "Line duties extended", B["changes"], O["changes"], better="neutral"),
        kpi("open_seats", "Open seats", len(open_seats), len(open_seats), better="neutral"),
    ]
    if blind is not None:
        kpis.append(kpi("illegal_avoided", "Illegal duties a rules-blind plan would fly", len(blind_illegal), 0))
    insights = []
    if B["total"] > O["total"]:
        insights.append(f"The optimized plan costs ${O['total']:,.0f} against ${B['total']:,.0f} for first-legal-reserve "
                        f"(${B['total'] - O['total']:,.0f} less) with {O['cancellations']} cancellation(s) instead of {B['cancellations']}.")
    if enforced:
        removed = sum(rejected.values())
        insights.append(f"{len(enforced)} ontology rule(s) checked {considered:,} candidate duties; {removed:,} were removed as illegal, "
                        f"{len(cands):,} legal duties went to the solver.")
    if blind is not None and blind_illegal:
        saved = max(0, O["cancellations"] - blind["cancellations"])
        insights.append(f"A plan that ignores the rules would cancel {saved} fewer flight(s) by flying {len(blind_illegal)} illegal "
                        f"duty(ies), for example {blind_illegal[0]}.")
    for rid, items in broken.items():
        r = next(x for x in rules if x["id"] == rid)
        insights.append(f"\"{r['name']}\" breaks {len(items)} planned duty(ies): {items[0]}.")
    return {
        "kpis": kpis,
        "tables": [
            table("plan", "Crew changes", [("pilot", "Pilot", "string"), ("seat", "Seat", "string"), ("action", "Action", "string"),
                                            ("flights", "Duty", "string"), ("covers", "Covers", "string"), ("report", "Report", "string"),
                                            ("release", "Release", "string"), ("duty_h", "Duty h", "number"), ("duty_limit_h", "Limit h", "number"),
                                            ("flight_h", "Flight h", "number"), ("cost", "Cost", "currency"), ("notes", "Soft rules", "string")], plan_rows),
            table("seats", "Open seats", [("flight", "Flight", "string"), ("route", "Route", "string"), ("departure", "Departs", "string"),
                                          ("seat", "Seat", "string"), ("why_open", "Why open", "string"), ("baseline", "First legal reserve", "string"),
                                          ("optimized", "Optimized", "string")], seat_rows),
            table("rules", "Ontology rules applied", [("rule", "Rule", "string"), ("citation", "Citation", "string"), ("kind", "Kind", "string"),
                                                      ("limit", "Limit", "string"), ("severity", "Severity", "string"), ("enforced", "Enforced", "string"),
                                                      ("planned_broken", "Planned duties broken", "integer"),
                                                      ("candidates_removed", "Candidate duties removed", "integer")], rule_rows,
                  note="Rules come from the product's certified ontology; each candidate duty is checked before the solver sees it."),
        ],
        "charts": [{"kind": "bars", "key": "outcome", "title": "Open seats: who covers them", "unit": "seats",
                    "categories": ["Reserve", "Extended duty", "Cancelled"],
                    "series": [{"name": "First legal reserve", "values": [B["seat_reserve"], B["seat_extended"], B["seat_cancelled"]], "role": "baseline"},
                               {"name": "Optimized", "values": [O["seat_reserve"], O["seat_extended"], O["seat_cancelled"]], "role": "optimized"}]}],
        "insights": insights,
        "warnings": warnings,
        "objective": {"baseline": B["total"], "optimized": O["total"], "unit": "$", "sense": "min", "label": "Cancellation + crew cost"},
        "stats": {**stats, "buildMs": round(build_ms, 1), "candidates": len(cands), "candidatesConsidered": considered},
        "objectiveReport": objective,
        "rulesApplied": [{"id": r["id"], "name": r.get("name"), "enforced": R.enforced(r), "removed": rejected.get(r["id"], 0),
                          "plannedBroken": len(broken.get(r["id"], []))} for r in rules],
    }


def summarize(chosen, cancelled, flights, p, open_seats):
    cancelled = set(cancelled)
    crew_cost = sum(cd[4] for cd in chosen)
    pax = sum(flights[f]["passengers"] for f in cancelled)
    seats_by = defaultdict(int)
    for cd in chosen:
        seats_by[cd[5]] += len(cd[2])
    return {"total": crew_cost + p["cancel_cost"] * pax, "cancellations": len(cancelled), "pax": pax,
            "reserves": sum(1 for cd in chosen if cd[5] == "reserve"),
            "changes": sum(1 for cd in chosen if cd[5] in ("extended", "reassigned")),
            "seat_reserve": seats_by["reserve"] + seats_by["reassigned"], "seat_extended": seats_by["extended"],
            "seat_cancelled": sum(1 for (fid, _) in open_seats if fid in cancelled)}


def greedy(open_seats, flights, crew, free, cands):
    """Open seats in departure order; the cheapest legal reserve/free pilot at the station takes the longest legal run
    of open legs starting there; seats nobody can take cancel their flight."""
    taken, used, chosen = set(), set(), []
    by_crew = defaultdict(list)
    for cd in cands:
        if cd[5] in ("reserve", "reassigned"):
            by_crew[cd[0]].append(cd)
    for (fid, seat) in sorted(open_seats, key=lambda s: (flights[s[0]]["departure"], s[1])):
        if (fid, seat) in taken:
            continue
        best = None
        for cid in sorted(free, key=lambda c: (float(crew[c].get("hourly_pay") or 0), c)):
            if cid in used:
                continue
            opts = [cd for cd in by_crew.get(cid, []) if cd[2][0] == fid and cd[3] == seat
                    and not any((f, seat) in taken for f in cd[2])]
            if opts:
                best = max(opts, key=lambda cd: (len(cd[2]), -cd[4]))
                break
        if best:
            chosen.append(best)
            used.add(best[0])
            taken.update((f, seat) for f in best[2])
    cancelled = sorted({fid for (fid, seat) in open_seats if (fid, seat) not in taken})
    return chosen, cancelled
