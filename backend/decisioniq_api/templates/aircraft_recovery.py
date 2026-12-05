"""Airline disruption recovery (MIP).

Decides, for one operating day, which flights to fly on time, delay (in discrete steps) or cancel, and which fleet type
flies each one, after aircraft go out of service (AOG), an airport closes (ground stop) or departures are held
(ATC delay program).

Model: one time-space network per fleet type. Nodes are (station, time) events; every flight has one copy per allowed
delay; a copy flown by type k moves one aircraft of type k from (origin, departure) to (destination, arrival + turn).
Ground arcs carry idle aircraft forward. Aircraft enter at their first planned departure (or when their AOG ends).
Flows are integral, so the solution is decomposed back into tail-number rotations afterwards.

Objective = passenger delay cost + cancellation cost + spilled passengers (smaller aircraft) + fleet-swap cost
            + aircraft out of position at the end of the day.
Baseline ("no action") = keep every planned tail, let delays propagate, cancel when a flight can't go within the max
delay (the aircraft then stays where it is, so its later flights from elsewhere cancel too).
"""
from __future__ import annotations

import time
from collections import defaultdict
from datetime import datetime, timedelta

import pulp

from core import DatasetSpec, FieldSpec, ObjectiveSpec, ParamSpec, TemplateSpec, Workspace, DataError, kpi, optimize, table, value

SPEC = TemplateSpec(
    id="aircraft_recovery",
    name="Airline disruption recovery",
    category="Airline operations",
    problem="MIP",
    icon="plane",
    description="Re-plan a day of flying after aircraft go out of service, an airport closes or departures are held: "
                "choose which flights to delay, cancel or move to another aircraft at the lowest total cost.",
    datasets=[
        DatasetSpec("flights", "Flights", "One row per scheduled flight leg of the operating day.", key="id",
                    hints=["flight", "leg", "schedule"], refs={"aircraft": "aircraft.id"},
                    fields=[
                        FieldSpec("id", "Flight id", "string", hints=["flight_id", "id", "leg_id"]),
                        FieldSpec("number", "Flight number", "string", False, hints=["flight_number", "flight_no", "number"]),
                        FieldSpec("origin", "Origin airport", "string", hints=["origin", "departure_airport", "from", "origin_code"]),
                        FieldSpec("destination", "Destination airport", "string", hints=["destination", "arrival_airport", "to", "destination_code"]),
                        FieldSpec("departure", "Scheduled departure", "datetime", hints=["scheduled_departure", "departure", "std", "dep_time"]),
                        FieldSpec("arrival", "Scheduled arrival", "datetime", hints=["scheduled_arrival", "arrival", "sta", "arr_time"]),
                        FieldSpec("passengers", "Booked passengers", "integer", hints=["booked_passengers", "passengers", "pax", "bookings"]),
                        FieldSpec("aircraft", "Planned aircraft (tail)", "string", hints=["assigned_tail", "tail_number", "tail", "aircraft"]),
                    ]),
        DatasetSpec("aircraft", "Aircraft", "One row per aircraft (tail) that can fly the day.", key="id",
                    hints=["aircraft", "tail", "fleet", "plane"],
                    fields=[
                        FieldSpec("id", "Tail number", "string", hints=["tail_number", "tail", "registration", "aircraft_id"]),
                        FieldSpec("fleet_type", "Aircraft type", "string", hints=["aircraft_type", "fleet_type", "type", "model"]),
                        FieldSpec("seats", "Seat capacity", "integer", hints=["seat_capacity", "seats", "capacity"]),
                        FieldSpec("base", "Home base", "string", False, hints=["home_base", "base", "station"]),
                        FieldSpec("status", "Status", "string", False, hints=["status"]),
                    ]),
        DatasetSpec("airports", "Airports", "Stations with their minimum turn time.", required=False, key="code",
                    hints=["airport", "station"],
                    fields=[
                        FieldSpec("code", "Airport code", "string", hints=["airport_code", "code", "iata", "station"]),
                        FieldSpec("min_turn", "Minimum turn (minutes)", "integer", False, hints=["min_turn_minutes", "min_turn", "turn_time"]),
                    ]),
        DatasetSpec("disruptions", "Disruptions", "Active disruptions: aircraft out of service, airport closures, ATC holds.",
                    required=False, hints=["disruption", "irregular", "event", "incident"], refs={"aircraft": "aircraft.id"},
                    fields=[
                        FieldSpec("type", "Disruption type", "string", hints=["disruption_type", "type", "category"]),
                        FieldSpec("airport", "Airport", "string", False, hints=["airport_code", "airport", "station"]),
                        FieldSpec("aircraft", "Aircraft (tail)", "string", False, hints=["tail_number", "tail", "aircraft"]),
                        FieldSpec("start", "Start", "datetime", hints=["start_time", "start", "from"]),
                        FieldSpec("end", "End", "datetime", hints=["end_time", "end", "until"]),
                        FieldSpec("delay_minutes", "Hold (minutes)", "integer", False, hints=["delay_minutes", "delay", "hold_minutes"]),
                        FieldSpec("status", "Status", "string", False, hints=["status"]),
                    ]),
        DatasetSpec("policy", "Cost policy", "Recovery cost assumptions (first row is used).", required=False,
                    hints=["policy", "cost", "assumption"],
                    fields=[
                        FieldSpec("delay_cost", "Delay cost per passenger-minute", "number", False, hints=["delay_cost_per_pax_minute", "delay_cost"]),
                        FieldSpec("cancel_cost", "Cancellation cost per passenger", "number", False, hints=["cancellation_cost_per_pax", "cancel_cost"]),
                        FieldSpec("spill_cost", "Spill cost per passenger", "number", False, hints=["spill_cost_per_pax", "spill_cost"]),
                        FieldSpec("swap_cost", "Aircraft swap cost", "number", False, hints=["aircraft_swap_cost", "swap_cost"]),
                        FieldSpec("position_cost", "Out-of-position cost", "number", False, hints=["out_of_position_cost", "position_cost"]),
                        FieldSpec("max_delay", "Max delay (minutes)", "integer", False, hints=["max_delay_minutes", "max_delay"]),
                    ]),
    ],
    params=[
        ParamSpec("delay_cost", "Delay cost per passenger-minute", "number", 1.5, "$", "Compensation, care and goodwill per passenger per minute of delay.", 0, source="policy.delay_cost"),
        ParamSpec("cancel_cost", "Cancellation cost per passenger", "number", 350.0, "$", "Re-accommodation, refunds and compensation per cancelled passenger.", 0, source="policy.cancel_cost"),
        ParamSpec("spill_cost", "Spill cost per passenger", "number", 250.0, "$", "Cost per booked passenger who no longer fits when a smaller aircraft flies the flight.", 0, source="policy.spill_cost"),
        ParamSpec("swap_cost", "Fleet-type swap cost", "number", 500.0, "$", "Crew and catering cost of flying a flight with a different aircraft type than planned.", 0, source="policy.swap_cost"),
        ParamSpec("position_cost", "Out-of-position cost per aircraft", "number", 8000.0, "$", "Cost of an aircraft ending the day away from where tomorrow's schedule needs it.", 0, source="policy.position_cost"),
        ParamSpec("max_delay", "Maximum delay", "integer", 240, "min", "Longest delay allowed before a flight must be cancelled.", 0, 600, source="policy.max_delay", group="levers"),
        ParamSpec("default_turn", "Default turn time", "integer", 45, "min", "Used for airports without a minimum turn time.", 15, 180, group="levers"),
        ParamSpec("extra_aog_hours", "Extend every AOG by", "number", 0, "h", "What-if: maintenance takes longer than planned.", 0, 24, group="levers"),
        ParamSpec("ground_stop_extra_minutes", "Extend every ground stop by", "integer", 0, "min", "What-if: the closure lasts longer.", 0, 600, group="levers"),
    ],
    objectives=[
        ObjectiveSpec("total_cost", "Total disruption cost", "min", "$", "Delay + cancellation + spill + fleet swaps + out of position, priced with the costs below."),
        ObjectiveSpec("cancellations", "Flights cancelled", "min", "flights"),
        ObjectiveSpec("pax_disrupted", "Passengers disrupted", "min", "passengers", "Passengers on cancelled flights or flights delayed 15+ minutes."),
        ObjectiveSpec("pax_delay_minutes", "Passenger delay minutes", "min", "pax-min"),
        ObjectiveSpec("delayed_flights", "Flights delayed 15+ min", "min", "flights"),
        ObjectiveSpec("on_time_pct", "On-time flights (A15)", "max", "%", "Share of scheduled flights that operate less than 15 minutes late."),
        ObjectiveSpec("fleet_swaps", "Fleet-type swaps", "min", "flights", "Flights flown by a different aircraft type than planned."),
        ObjectiveSpec("out_of_position", "Aircraft out of position tonight", "min", "aircraft"),
    ],
)

DELAY_STEPS = [0, 5, 10, 15, 20, 30, 45, 60, 75, 90, 120, 150, 180, 240, 300, 360, 480, 600]


def _kind(t: str | None) -> str:
    s = (t or "").lower()
    if "aog" in s or "out of service" in s or "maintenance" in s or "grounded" in s:
        return "aog"
    if "ground stop" in s or "closure" in s or "closed" in s or "weather" in s:
        return "ground_stop"
    if "delay" in s or "atc" in s or "hold" in s or "program" in s:
        return "atc"
    return "other"


def run(ws: Workspace, p: dict, opts: dict) -> dict:
    t0 = time.perf_counter()
    warnings: list[str] = []
    flights = ws.rows('SELECT DISTINCT ON (id) * FROM flights WHERE id IS NOT NULL AND origin IS NOT NULL AND destination IS NOT NULL '
                      'AND departure IS NOT NULL AND arrival IS NOT NULL ORDER BY id, departure')
    aircraft = {a["id"]: a for a in ws.rows("SELECT DISTINCT ON (id) * FROM aircraft WHERE id IS NOT NULL ORDER BY id")}
    turns = {}
    if ws.has("airports"):
        turns = {r["code"]: r["min_turn"] for r in ws.rows("SELECT code, min_turn FROM airports WHERE code IS NOT NULL")}
    disruptions = ws.rows("SELECT * FROM disruptions") if ws.has("disruptions") else []
    disruptions = [d for d in disruptions if (d.get("status") or "active").lower() not in ("resolved", "closed", "cancelled", "inactive")]
    if not flights:
        raise DataError("No flights to plan.")
    _schedule_checks(ws, flights)
    for f in flights:
        f["passengers"] = int(f.get("passengers") or 0)
        f["number"] = f.get("number") or str(f["id"])
        if f["aircraft"] not in aircraft:
            warnings.append(f"Flight {f['number']} is planned on unknown aircraft {f['aircraft']}; it can only be re-assigned.")
    day_start = min(f["departure"] for f in flights).replace(hour=0, minute=0, second=0)
    day_end = day_start + timedelta(days=1, hours=6)  # late arrivals still count as today
    max_delay = int(p["max_delay"])
    steps = [s for s in DELAY_STEPS if s <= max_delay] or [0]

    def turn(st: str) -> int:
        v = turns.get(st)
        return int(v) if v else int(p["default_turn"])

    # ---------------- disruptions -> rules
    aog: dict[str, tuple[datetime, datetime, str]] = {}
    closures: list[tuple[str, datetime, datetime, str]] = []
    holds: list[tuple[str, datetime, datetime, int, str]] = []
    for d in disruptions:
        k = _kind(d.get("type"))
        desc = d.get("type") or "disruption"
        if k == "aog" and d.get("aircraft"):
            end = d["end"] + timedelta(hours=float(p["extra_aog_hours"]))
            aog[d["aircraft"]] = (d["start"], end, desc)
        elif k == "ground_stop" and d.get("airport"):
            closures.append((d["airport"], d["start"], d["end"] + timedelta(minutes=int(p["ground_stop_extra_minutes"])), desc))
        elif k == "atc" and d.get("airport"):
            holds.append((d["airport"], d["start"], d["end"], int(d.get("delay_minutes") or 30), desc))
        else:
            warnings.append(f"Disruption '{desc}' was not understood (needs an aircraft for AOG, or an airport for a closure/hold) and is ignored.")

    def closed(st: str, t: datetime) -> bool:
        return any(a == st and s <= t < e for a, s, e, _ in closures)

    def hold_needed(f: dict) -> int:
        return max([m for a, s, e, m, _ in holds if a == f["origin"] and s <= f["departure"] < e], default=0)

    # ---------------- planned rotations
    by_tail: dict[str, list[dict]] = defaultdict(list)
    for f in flights:
        by_tail[f["aircraft"]].append(f)
    for legs in by_tail.values():
        legs.sort(key=lambda x: x["departure"])
    types = sorted({a["fleet_type"] for a in aircraft.values() if a.get("fleet_type")})
    seats = {}
    for a in aircraft.values():
        seats[a["fleet_type"]] = max(seats.get(a["fleet_type"], 0), int(a.get("seats") or 0))
    planned_type = {f["id"]: aircraft.get(f["aircraft"], {}).get("fleet_type") for f in flights}

    # aircraft availability
    avail = []  # (tail, type, station, ready, planned_end_station)
    excluded = []
    for tail, a in aircraft.items():
        if (a.get("status") or "active").lower() in ("retired", "stored", "inactive"):
            continue
        legs = by_tail.get(tail, [])
        start_st = legs[0]["origin"] if legs else (a.get("base") or None)
        if not start_st:
            continue
        ready = legs[0]["departure"] if legs else day_start + timedelta(hours=5)
        end_st = legs[-1]["destination"] if legs else start_st
        if tail in aog:
            s, e, _ = aog[tail]
            if e >= day_end - timedelta(hours=6) and s <= ready + timedelta(hours=1):
                excluded.append(tail)
                continue
            if s <= ready:
                ready = max(ready, e)
            # an AOG starting later in the day ends flying at its start: modelled as unavailable after s
        avail.append((tail, a["fleet_type"], start_st, ready, end_st, aog.get(tail)))
    # aircraft whose AOG begins mid-day: they must be back at a station before it (handled in baseline; in the
    # optimiser they are treated as leaving the network at that time).
    planned_end = defaultdict(int)
    for tail, k, st, ready, end_st, _ in avail:
        planned_end[(k, end_st)] += 1

    # ---------------- flight copies
    copies = []  # dict(f, delay, dep, arr)
    for f in flights:
        need = hold_needed(f)
        for dly in steps:
            if dly < need:
                continue
            dep = f["departure"] + timedelta(minutes=dly)
            arr = f["arrival"] + timedelta(minutes=dly)
            if closed(f["origin"], dep) or closed(f["destination"], arr):
                continue
            copies.append({"f": f, "delay": dly, "dep": dep, "arr": arr})

    # ---------------- baseline: keep tails, propagate
    base = baseline(flights, by_tail, aircraft, avail, excluded, aog, closed, hold_needed, turn, p, steps)

    # ---------------- model
    prob = pulp.LpProblem("aircraft_recovery", pulp.LpMinimize)
    x = {}
    cost_terms = []
    for ci, c in enumerate(copies):
        f = c["f"]
        for k in types:
            v = pulp.LpVariable(f"x_{ci}_{types.index(k)}", cat="Binary")
            x[(ci, k)] = v
            spill = max(0, f["passengers"] - seats.get(k, 0))
            coef = (f["passengers"] * c["delay"] * p["delay_cost"] + spill * p["spill_cost"]
                    + (p["swap_cost"] if planned_type.get(f["id"]) not in (None, k) else 0))
            if coef:
                cost_terms.append(coef * v)
    cancel = {f["id"]: pulp.LpVariable(f"cancel_{i}", cat="Binary") for i, f in enumerate(flights)}
    for f in flights:
        cost_terms.append(f["passengers"] * p["cancel_cost"] * cancel[f["id"]])
    copies_of = defaultdict(list)
    for ci, c in enumerate(copies):
        copies_of[c["f"]["id"]].append(ci)
    for f in flights:
        prob += pulp.lpSum(x[(ci, k)] for ci in copies_of[f["id"]] for k in types) + cancel[f["id"]] == 1

    # time-space network per type & station
    events = defaultdict(lambda: defaultdict(lambda: {"sup": 0, "in": [], "out": [], "leave": 0}))
    for tail, k, st, ready, end_st, a in avail:
        events[(k, st)][ready]["sup"] += 1
    for ci, c in enumerate(copies):
        f = c["f"]
        for k in types:
            events[(k, f["origin"])][c["dep"]]["out"].append(x[(ci, k)])
            events[(k, f["destination"])][c["arr"] + timedelta(minutes=turn(f["destination"]))]["in"].append(x[(ci, k)])
    # mid-day AOG (starts after the aircraft entered): one aircraft of that type must be on the ground at its base
    # station at the AOG start and leaves the network until it ends (re-enters there).
    for tail, k, st, ready, end_st, a in avail:
        if a and a[0] > ready:
            s, e, _ = a
            base_st = aircraft[tail].get("base") or st
            events[(k, base_st)][s]["leave"] += 1
            if e < day_end:
                events[(k, base_st)][e]["sup"] += 1
    end_count = {}
    gid = 0
    for (k, st), evs in events.items():
        times = sorted(evs)
        prev = None
        for t in times:
            e = evs[t]
            gid += 1
            g = pulp.LpVariable(f"g_{gid}", lowBound=0, cat="Integer")
            prob += (e["sup"] + pulp.lpSum(e["in"]) + (prev if prev is not None else 0)
                     == pulp.lpSum(e["out"]) + e["leave"] + g), f"bal_{gid}"
            prev = g
        end_count[(k, st)] = prev
    dev = {}
    for key, n in planned_end.items():
        d = pulp.LpVariable(f"dev_{len(dev)}", lowBound=0)
        dev[key] = d
        prob += d >= n - (end_count.get(key) if end_count.get(key) is not None else 0), f"pos_{len(dev)}"
        cost_terms.append(p["position_cost"] * d)
    # KPIs as linear expressions: any of them can be optimised or bounded (see core.optimize)
    pax = {f["id"]: f["passengers"] for f in flights}
    late = [(ci, k) for (ci, k) in x if copies[ci]["delay"] >= 15]
    terms = {
        "total_cost": pulp.lpSum(cost_terms),
        "cancellations": pulp.lpSum(cancel.values()),
        "pax_disrupted": pulp.lpSum(pax[f] * c for f, c in cancel.items()) + pulp.lpSum(copies[ci]["f"]["passengers"] * x[(ci, k)] for ci, k in late),
        "pax_delay_minutes": pulp.lpSum(copies[ci]["f"]["passengers"] * copies[ci]["delay"] * v for (ci, k), v in x.items() if copies[ci]["delay"]),
        "delayed_flights": pulp.lpSum(x[key] for key in late),
        "on_time_pct": (100.0 / len(flights)) * pulp.lpSum(v for (ci, k), v in x.items() if copies[ci]["delay"] < 15),
        "fleet_swaps": pulp.lpSum(v for (ci, k), v in x.items() if planned_type.get(copies[ci]["f"]["id"]) not in (None, k)),
        "out_of_position": pulp.lpSum(dev.values()),
    }
    build_ms = (time.perf_counter() - t0) * 1000

    stats, objective = optimize(prob, SPEC, terms, opts.get("objective"), float(opts.get("timeLimit", 30)),
                                float(opts.get("gapRel", 0.01)), mip=True)
    if stats.get("failedStep") or pulp.value(prob.objective) is None:
        why = "the targets can't all be met" if objective["targets"] else "no feasible plan exists"
        return {"stats": stats, "objectiveReport": objective,
                "warnings": warnings + [f"The solver stopped at \"{stats.get('failedStep', 'the objective')}\": {why}. Loosen a target or a lever."]}

    # ---------------- read the plan
    chosen = {}
    for (ci, k), v in x.items():
        if value(v) > 0.5:
            chosen[copies[ci]["f"]["id"]] = (copies[ci], k)
    plan = decompose(flights, chosen, avail, aircraft, turn)
    result = summarize(flights, chosen, plan, base, aircraft, planned_type, seats, p, excluded, aog, closures, holds,
                       planned_end, dev, warnings)
    result["stats"] = stats
    result["objectiveReport"] = objective
    on_time_base = 100.0 * sum(1 for f in flights if base["flights"][f["id"]]["status"] != "cancelled" and base["flights"][f["id"]]["delay"] < 15) / len(flights)
    result["kpis"].insert(4, kpi("on_time_pct", "On-time flights (A15)", on_time_base, objective["kpis"]["on_time_pct"], "%", better="higher", fmt="percent"))
    result["stats"]["buildMs"] = round(build_ms, 1)
    result["stats"]["flightCopies"] = len(copies)
    return result


def _schedule_checks(ws: Workspace, flights: list[dict]) -> None:
    """Schedule sanity the generic checks can't see: they passed unusable input (arrivals before departures, the same leg
    twice, rotations that jump between airports, 90 days fed to a one-day template) and the plan was then nonsense."""
    def add(check: str, bad: int, detail_bad: str, detail_ok: str):
        ws.checks.append({"dataset": "flights", "label": "Flights", "check": check,
                          "status": "warning" if bad else "ok", "detail": detail_bad if bad else detail_ok})

    n = sum(1 for f in flights if f["arrival"] <= f["departure"])
    add("arrival after departure", n, f"{n:,} flights arrive at or before they depart; their block times are wrong",
        "every flight arrives after it departs")
    legs = defaultdict(int)
    for f in flights:
        legs[(f.get("number"), f["origin"], f["destination"], f["departure"])] += 1
    n = sum(c - 1 for c in legs.values() if c > 1)
    add("no duplicate legs", n, f"{n:,} flights repeat another leg (same number, route and departure)", "no leg appears twice")
    by_tail = defaultdict(list)
    for f in flights:
        if f.get("aircraft"):
            by_tail[f["aircraft"]].append(f)
    n = 0
    for tail_legs in by_tail.values():
        tail_legs.sort(key=lambda x: x["departure"])
        n += sum(1 for a, b in zip(tail_legs, tail_legs[1:]) if b["origin"] != a["destination"])
    add("rotations connect", n, f"{n:,} flights leave from an airport their aircraft did not fly to; "
        "if nothing changes they are cancelled", "each aircraft's next flight leaves where its last one landed")
    days = len({f["departure"].date() for f in flights})
    add("one operating day", 1 if days > 2 else 0,
        f"The flights span {days} days, but this template plans one operating day; filter Which rows to one day",
        "the flights fit one operating day")


def baseline(flights, by_tail, aircraft, avail, excluded, aog, closed, hold_needed, turn, p, steps):
    """No recovery action: each tail flies its own rotation; delays propagate; cancel beyond max delay."""
    out = {}
    ends = {}
    av = {t: (st, ready, a) for t, k, st, ready, end_st, a in avail}
    for tail, legs in by_tail.items():
        if tail in excluded or tail not in av:
            for f in legs:
                out[f["id"]] = {"status": "cancelled", "delay": 0, "tail": None}
            continue
        station, ready, a = av[tail]
        for f in legs:
            if f["origin"] != station:
                out[f["id"]] = {"status": "cancelled", "delay": 0, "tail": None}
                continue
            dep = max(f["departure"], ready, f["departure"] + timedelta(minutes=hold_needed(f)))
            # wait out closures at origin/destination
            for _ in range(48):
                arr = dep + (f["arrival"] - f["departure"])
                if closed(f["origin"], dep) or closed(f["destination"], arr):
                    dep += timedelta(minutes=15)
                else:
                    break
            if a and a[0] > f["departure"] - timedelta(minutes=1) and a[0] < dep + (f["arrival"] - f["departure"]):
                # the aircraft goes AOG during this flight window: it waits until maintenance ends
                dep = max(dep, a[1])
            delay = int((dep - f["departure"]).total_seconds() // 60)
            # the plan can only delay in the model's steps (0, 5, 10, 15, 20, 30…): price "nothing changes" on the same
            # steps, or a 7-minute knock-on delay made the baseline cheaper than any plan and "Optimal" cost more
            delay = next((s for s in steps if s >= delay), delay)
            dep = f["departure"] + timedelta(minutes=delay)
            if delay > p["max_delay"]:
                out[f["id"]] = {"status": "cancelled", "delay": 0, "tail": None}
                continue
            arr = dep + (f["arrival"] - f["departure"])
            out[f["id"]] = {"status": "delayed" if delay > 0 else "on_time", "delay": delay, "tail": tail, "dep": dep, "arr": arr}
            station = f["destination"]
            ready = arr + timedelta(minutes=turn(station))
        ends[tail] = station
    return {"flights": out, "ends": ends}


def decompose(flights, chosen, avail, aircraft, turn):
    """Turns the integral per-type flows into tail rotations (keeps the planned tail whenever it is there)."""
    pool = defaultdict(list)  # (type, station) -> [(ready, tail)]
    for tail, k, st, ready, end_st, a in avail:
        pool[(k, st)].append([ready, tail, a])
    legs = sorted(chosen.values(), key=lambda ck: (ck[0]["dep"], ck[0]["arr"]))
    assigned = {}
    for c, k in legs:
        f = c["f"]
        cands = [e for e in pool[(k, f["origin"])] if e[0] <= c["dep"] and not (e[2] and e[2][0] < c["arr"] + timedelta(minutes=1) and e[2][1] > c["dep"] and e[0] <= e[2][0])]
        if not cands:
            cands = [e for e in pool[(k, f["origin"])] if e[0] <= c["dep"]]
        if not cands:
            assigned[f["id"]] = None
            continue
        pick = next((e for e in cands if e[1] == f["aircraft"]), None) or min(cands, key=lambda e: e[0])
        pool[(k, f["origin"])].remove(pick)
        assigned[f["id"]] = pick[1]
        pool[(k, f["destination"])].append([c["arr"] + timedelta(minutes=turn(f["destination"])), pick[1], pick[2]])
    ends = {}
    for (k, st), items in pool.items():
        for ready, tail, a in items:
            ends[tail] = st
    return {"tails": assigned, "ends": ends}


def summarize(flights, chosen, plan, base, aircraft, planned_type, seats, p, excluded, aog, closures, holds, planned_end, dev, warnings):
    rows = []
    gantt = defaultdict(list)
    tot = {"opt": defaultdict(float), "base": defaultdict(float)}
    for f in sorted(flights, key=lambda x: x["departure"]):
        b = base["flights"][f["id"]]
        pax = f["passengers"]
        # baseline cost
        if b["status"] == "cancelled":
            tot["base"]["cancel_cost"] += pax * p["cancel_cost"]
            tot["base"]["cancelled"] += 1
            tot["base"]["pax_disrupted"] += pax
        else:
            # the planned aircraft's seats, as the plan is priced (spill was missing from the baseline)
            bspill = max(0, pax - seats.get(planned_type.get(f["id"]), pax))
            tot["base"]["spill_cost"] += bspill * p["spill_cost"]
            tot["base"]["spilled"] += bspill
            tot["base"]["delay_cost"] += pax * b["delay"] * p["delay_cost"]
            tot["base"]["delay_minutes"] += b["delay"]
            tot["base"]["pax_delay_minutes"] += pax * b["delay"]
            tot["base"]["delayed"] += 1 if b["delay"] >= 15 else 0
            tot["base"]["pax_disrupted"] += pax if b["delay"] >= 15 else 0
            tot["base"]["operated"] += 1
        ck = chosen.get(f["id"])
        if ck is None:
            action, dly, tail, k = "Cancel", None, None, None
            tot["opt"]["cancel_cost"] += pax * p["cancel_cost"]
            tot["opt"]["cancelled"] += 1
            tot["opt"]["pax_disrupted"] += pax
            dep = arr = None
            cost = pax * p["cancel_cost"]
        else:
            c, k = ck
            dly = c["delay"]
            dep, arr = c["dep"], c["arr"]
            tail = plan["tails"].get(f["id"])
            spill = max(0, pax - seats.get(k, 0))
            swapc = p["swap_cost"] if planned_type.get(f["id"]) not in (None, k) else 0
            cost = pax * dly * p["delay_cost"] + spill * p["spill_cost"] + swapc
            tot["opt"]["delay_cost"] += pax * dly * p["delay_cost"]
            tot["opt"]["spill_cost"] += spill * p["spill_cost"]
            tot["opt"]["swap_cost"] += swapc
            tot["opt"]["spilled"] += spill
            tot["opt"]["delay_minutes"] += dly
            tot["opt"]["pax_delay_minutes"] += pax * dly
            tot["opt"]["delayed"] += 1 if dly >= 15 else 0
            tot["opt"]["pax_disrupted"] += pax if dly >= 15 else 0
            tot["opt"]["operated"] += 1
            tot["opt"]["type_swaps"] += 1 if swapc else 0
            tot["opt"]["tail_swaps"] += 1 if tail and tail != f["aircraft"] else 0
            if tail and tail != f["aircraft"]:
                action = "Swap aircraft" + (f" + delay {dly} min" if dly else "")
            elif dly:
                action = f"Delay {dly} min"
            else:
                action = "Fly as planned"
            gantt[tail or "?"].append({"flight": f["number"], "from": f["origin"], "to": f["destination"],
                                       "dep": dep.isoformat(), "arr": arr.isoformat(), "delay": dly,
                                       "swapped": bool(tail and tail != f["aircraft"])})
        rows.append({
            "flight": f["number"], "origin": f["origin"], "destination": f["destination"],
            "scheduled": f["departure"].isoformat(), "planned_tail": f["aircraft"],
            "planned_type": planned_type.get(f["id"]), "passengers": pax,
            "baseline": "Cancel" if b["status"] == "cancelled" else (f"Delay {b['delay']} min" if b["delay"] else "As planned"),
            "action": action, "new_departure": dep.isoformat() if dep else None,
            "delay": dly, "tail": tail, "type": k, "cost": round(cost, 2),
        })
    # positioning
    base_out = 0
    for (k, st), n in planned_end.items():
        have = sum(1 for t, s in base["ends"].items() if s == st and aircraft.get(t, {}).get("fleet_type") == k)
        base_out += max(0, n - have)
    opt_out = sum(value(d) for d in dev.values())
    tot["base"]["position_cost"] = base_out * p["position_cost"]
    tot["opt"]["position_cost"] = opt_out * p["position_cost"]
    for side in ("base", "opt"):
        t = tot[side]
        t["total"] = t["delay_cost"] + t["cancel_cost"] + t["spill_cost"] + t["swap_cost"] + t["position_cost"]
    B, O = tot["base"], tot["opt"]
    kpis = [
        kpi("total_cost", "Total disruption cost", B["total"], O["total"], "$", fmt="currency"),
        kpi("cancelled", "Flights cancelled", B["cancelled"], O["cancelled"]),
        kpi("delayed", "Flights delayed 15+ min", B["delayed"], O["delayed"]),
        kpi("pax_disrupted", "Passengers disrupted", B["pax_disrupted"], O["pax_disrupted"]),
        kpi("pax_delay_minutes", "Passenger delay minutes", B["pax_delay_minutes"], O["pax_delay_minutes"]),
        kpi("tail_swaps", "Aircraft swaps", 0, O["tail_swaps"], better="neutral"),
        kpi("out_of_position", "Aircraft out of position tonight", base_out, round(opt_out)),
    ]
    breakdown = [{"component": n, "baseline": round(B[k], 2), "optimized": round(O[k], 2)} for n, k in (
        ("Passenger delay", "delay_cost"), ("Cancellations", "cancel_cost"), ("Spilled passengers", "spill_cost"),
        ("Fleet-type swaps", "swap_cost"), ("Aircraft out of position", "position_cost"))]
    # disruptions explained
    drows = []
    for tail, (s, e, desc) in aog.items():
        drows.append({"disruption": desc, "where": tail, "window": f"{s:%H:%M}–{e:%H:%M}" if e.date() == s.date() else f"{s:%H:%M} → all day",
                      "rule": "Aircraft cannot fly in this window" + (" (whole day: removed)" if tail in excluded else "")})
    for st, s, e, desc in closures:
        drows.append({"disruption": desc, "where": st, "window": f"{s:%H:%M}–{e:%H:%M}", "rule": "No departures or arrivals"})
    for st, s, e, m, desc in holds:
        drows.append({"disruption": desc, "where": st, "window": f"{s:%H:%M}–{e:%H:%M}", "rule": f"Departures held at least {m} min"})
    insights = []
    saved = B["total"] - O["total"]
    if saved > 0:
        insights.append(f"The recovery plan costs ${O['total']:,.0f} against ${B['total']:,.0f} if nothing is changed: ${saved:,.0f} ({saved / max(B['total'], 1):.0%}) less.")
    elif saved < -0.5:
        # the no-change schedule isn't a plan the model may choose (a leg leaves from where its aircraft isn't, or the
        # schedule breaks a rule or target): say so instead of an unexplained "Optimal" that costs more
        insights.append(f"The plan costs ${-saved:,.0f} more than leaving the schedule as it is (${B['total']:,.0f}). Leaving it as it is "
                        "is not allowed in the model: the schedule breaks a rule, a target or the aircraft rotations (see the data checks), "
                        "so the cheapest plan that keeps every rule costs more.")
    if B["cancelled"] != O["cancelled"]:
        insights.append(f"It cancels {int(O['cancelled'])} flights instead of {int(B['cancelled'])}, protecting {int(B['pax_disrupted'] - O['pax_disrupted']):,} passengers from disruption.")
    if O["tail_swaps"]:
        insights.append(f"{int(O['tail_swaps'])} flights move to another aircraft ({int(O['type_swaps'])} of them to a different aircraft type).")
    spares = [t for t, a in aircraft.items() if t not in {f['aircraft'] for f in flights} and any(g for g in gantt.get(t, []))]
    if spares:
        insights.append(f"Spare aircraft used: {', '.join(sorted(spares))}.")
    if opt_out:
        insights.append(f"{round(opt_out)} aircraft end the day away from where tomorrow's schedule starts; repositioning is priced at ${p['position_cost']:,.0f} each.")
    # gantt incl. AOG blocks and baseline
    gantt_out = []
    for tail in sorted(aircraft):
        a = aircraft[tail]
        blocks = sorted(gantt.get(tail, []), key=lambda g: g["dep"])
        out = None
        if tail in aog:
            s, e, desc = aog[tail]
            out = {"start": s.isoformat(), "end": e.isoformat(), "label": desc}
        gantt_out.append({"tail": tail, "type": a.get("fleet_type"), "legs": blocks, "aog": out})
    columns = [("flight", "Flight", "string"), ("origin", "From", "string"), ("destination", "To", "string"),
               ("scheduled", "Scheduled", "datetime"), ("passengers", "Pax", "integer"),
               ("planned_tail", "Planned aircraft", "string"), ("baseline", "If nothing changes", "string"),
               ("action", "Recommended", "string"), ("new_departure", "New departure", "datetime"),
               ("tail", "Aircraft", "string"), ("type", "Type", "string"), ("cost", "Cost", "currency")]
    return {
        "kpis": kpis,
        "tables": [table("decisions", "Flight decisions", columns, rows, "Every flight of the day with the recommended action."),
                   table("cost_breakdown", "Cost breakdown", [("component", "Component", "string"), ("baseline", "If nothing changes", "currency"),
                                                               ("optimized", "Recovery plan", "currency")], breakdown),
                   table("disruptions", "Disruptions applied", [("disruption", "Disruption", "string"), ("where", "Where", "string"),
                                                                 ("window", "When", "string"), ("rule", "Rule in the model", "string")], drows)],
        "charts": [{"kind": "gantt", "key": "rotations", "title": "Aircraft rotations after recovery", "rows": gantt_out}],
        "insights": insights,
        "warnings": warnings,
        "objective": {"baseline": B["total"], "optimized": O["total"], "unit": "$", "sense": "min", "label": "Total disruption cost"},
    }
