"""Supply network re-plan (LP).

For one planning week: how much each plant makes of each product, and how it flows plant -> distribution center ->
market, at the lowest cost of production + freight + handling + delivery + unmet demand (lost margin).
Disruptions reduce a plant's or a DC's capacity for the weeks they cover.

Three plans are compared:
  * "No disruption": the optimal plan as if nothing happened (reference)
  * Baseline ("keep the plan"): the no-disruption plan with disrupted plants/DCs scaled down; what can't move is lost
  * Optimized: re-solved with the disrupted capacities
Shadow prices (LP duals) of the binding capacities show what one more unit of capacity would be worth.
"""
from __future__ import annotations

import time
from collections import defaultdict
from datetime import date, timedelta

import pulp

import rules as R

from core import DatasetSpec, FieldSpec, ObjectiveSpec, ParamSpec, TemplateSpec, Workspace, DataError, kpi, optimize, solve, table, value

SPEC = TemplateSpec(
    id="supply_network",
    name="Supply network re-plan",
    category="Supply chain",
    problem="LP",
    icon="truck",
    description="Re-plan production and distribution for a week after a plant or distribution center loses capacity: "
                "where to make each product and how to route it to every market at the lowest total cost.",
    datasets=[
        DatasetSpec("plants", "Plants", "Manufacturing sites.", key="id", hints=["plant", "factory", "site", "facility"],
                    fields=[FieldSpec("id", "Plant id", "string", hints=["plant_id", "id"]),
                            FieldSpec("name", "Plant name", "string", False, hints=["plant_name", "name"])]),
        DatasetSpec("products", "Products", "Products / SKUs planned.", key="id", required=False, hints=["product", "sku", "item"],
                    fields=[FieldSpec("id", "Product id", "string", hints=["product_id", "sku", "id"]),
                            FieldSpec("name", "Product name", "string", False, hints=["product_name", "name"]),
                            FieldSpec("price", "List price", "number", False, hints=["list_price", "price", "unit_price"])]),
        DatasetSpec("capabilities", "Plant capabilities", "What each plant can make: unit cost and weekly capacity.",
                    hints=["plant_product", "capability", "production", "capacity"], refs={"plant": "plants.id", "product": "products.id"},
                    fields=[FieldSpec("plant", "Plant", "string", hints=["plant_id", "plant"]),
                            FieldSpec("product", "Product", "string", hints=["product_id", "product", "sku"]),
                            FieldSpec("unit_cost", "Unit production cost", "number", hints=["unit_production_cost", "unit_cost", "cost"]),
                            FieldSpec("max_units", "Weekly capacity (units)", "number", hints=["max_weekly_units", "capacity", "max_units"])]),
        DatasetSpec("dcs", "Distribution centers", "Warehouses between plants and markets.", key="id",
                    hints=["distribution_center", "dc", "warehouse", "depot"],
                    fields=[FieldSpec("id", "DC id", "string", hints=["dc_id", "warehouse_id", "id"]),
                            FieldSpec("name", "DC name", "string", False, hints=["dc_name", "name"]),
                            FieldSpec("throughput", "Weekly throughput (units)", "number", hints=["weekly_throughput_units", "throughput", "capacity"]),
                            FieldSpec("handling_cost", "Handling cost per unit", "number", False, hints=["handling_cost_per_unit", "handling_cost"])]),
        DatasetSpec("markets", "Markets", "Customer markets / regions.", key="id", required=False, hints=["market", "region", "customer"],
                    fields=[FieldSpec("id", "Market id", "string", hints=["market_id", "region_id", "id"]),
                            FieldSpec("name", "Market name", "string", False, hints=["market_name", "name"])]),
        DatasetSpec("demand", "Demand forecast", "Units each market needs of each product, by week.",
                    hints=["demand", "forecast"], refs={"market": "markets.id", "product": "products.id"},
                    fields=[FieldSpec("market", "Market", "string", hints=["market_id", "market", "region"]),
                            FieldSpec("product", "Product", "string", hints=["product_id", "product", "sku"]),
                            FieldSpec("week", "Week", "date", hints=["week_start", "week", "period", "date"]),
                            FieldSpec("units", "Forecast units", "number", hints=["forecast_units", "units", "quantity", "demand"]),
                            FieldSpec("penalty", "Unmet penalty per unit", "number", False, hints=["unmet_penalty_per_unit", "penalty", "lost_margin"])]),
        DatasetSpec("inbound_lanes", "Plant → DC lanes", "Freight lanes from plants to distribution centers.",
                    hints=["plant_dc_lane", "inbound", "lane", "freight"], refs={"plant": "plants.id", "dc": "dcs.id"},
                    fields=[FieldSpec("plant", "Plant", "string", hints=["plant_id", "plant", "origin"]),
                            FieldSpec("dc", "DC", "string", hints=["dc_id", "dc", "destination"]),
                            FieldSpec("cost", "Freight cost per unit", "number", hints=["freight_cost_per_unit", "cost", "rate"]),
                            FieldSpec("max_units", "Lane capacity (units/week)", "number", False, hints=["max_weekly_units", "capacity"])]),
        DatasetSpec("outbound_lanes", "DC → market lanes", "Delivery lanes from distribution centers to markets.",
                    hints=["dc_market_lane", "outbound", "delivery", "lane"], refs={"dc": "dcs.id", "market": "markets.id"},
                    fields=[FieldSpec("dc", "DC", "string", hints=["dc_id", "dc", "origin"]),
                            FieldSpec("market", "Market", "string", hints=["market_id", "market", "destination"]),
                            FieldSpec("cost", "Delivery cost per unit", "number", hints=["delivery_cost_per_unit", "cost", "rate"])]),
        DatasetSpec("disruptions", "Disruptions", "Capacity losses at plants or DCs.", required=False,
                    hints=["disruption", "outage", "incident"], refs={"plant": "plants.id", "dc": "dcs.id"},
                    fields=[FieldSpec("plant", "Plant", "string", False, hints=["plant_id", "plant"]),
                            FieldSpec("dc", "DC", "string", False, hints=["dc_id", "dc", "warehouse"]),
                            FieldSpec("loss_pct", "Capacity loss %", "number", hints=["capacity_loss_pct", "loss_pct", "reduction"]),
                            FieldSpec("start", "From", "date", hints=["week_start", "start_date", "start"]),
                            FieldSpec("end", "To", "date", hints=["week_end", "end_date", "end"]),
                            FieldSpec("type", "Type", "string", False, hints=["disruption_type", "type"]),
                            FieldSpec("status", "Status", "string", False, hints=["status"])]),
    ],
    params=[
        ParamSpec("week", "Planning week", "date", None, "", "Week to plan; empty = the first week hit by a disruption.", group="levers"),
        ParamSpec("demand_change_pct", "Demand change", "number", 0, "%", "What-if: scale every forecast up or down.", -50, 100, group="levers"),
        ParamSpec("capacity_change_pct", "Plant capacity change", "number", 0, "%", "What-if: overtime (+) or a slowdown (-) at every plant.", -50, 50, group="levers"),
        ParamSpec("extra_loss_pct", "Extra disruption severity", "number", 0, "pts", "What-if: each disruption loses this many more points of capacity.", 0, 100, group="levers"),
        ParamSpec("unmet_penalty", "Unmet demand penalty per unit", "number", 60.0, "$", "Used when the forecast has no penalty per unit.", 0),
        ParamSpec("default_handling", "Default DC handling cost", "number", 0.8, "$", "Used when a DC has no handling cost.", 0),
    ],
    objectives=[
        ObjectiveSpec("total_cost", "Total cost (incl. lost margin)", "min", "$", "Production + freight + handling + delivery + lost margin on unmet demand."),
        ObjectiveSpec("unmet_units", "Units not delivered", "min", "units"),
        ObjectiveSpec("fill_rate_pct", "Demand filled", "max", "%"),
        ObjectiveSpec("logistics_cost", "Freight + handling + delivery", "min", "$"),
        ObjectiveSpec("production_cost", "Production cost", "min", "$"),
        ObjectiveSpec("operating_cost", "Operating cost (excl. lost margin)", "min", "$", "Production + logistics, without the unmet-demand penalty."),
    ],
    rules={"subject": ["capabilities", "plants", "inbound_lanes", "dcs", "demand", "markets", "products"],
           "kinds": ["max_capacity_utilization", "max_source_share", "min_fill_rate"]},
)

SUPPLY_KINDS = ("max_capacity_utilization", "max_source_share", "min_fill_rate")


def run(ws: Workspace, p: dict, opts: dict) -> dict:
    t0 = time.perf_counter()
    warnings: list[str] = []
    rules = [r for r in (opts.get("rules") or []) if r.get("enabled", True)]
    rule_list = [r for r in rules if r.get("kind") in SUPPLY_KINDS and (r.get("params") or {}).get("limit") is not None]
    for r in rules:
        if r not in rule_list:
            warnings.append(f"Rule \"{r.get('name')}\" ({r.get('kind')}) is not enforced by the supply network plan.")
    subj = lambda r: set(r.get("subjects") or [])
    caps = ws.rows("SELECT plant, product, avg(unit_cost) AS unit_cost, sum(max_units) AS max_units FROM capabilities "
                   "WHERE plant IS NOT NULL AND product IS NOT NULL GROUP BY 1, 2")
    dcs = {r["id"]: r for r in ws.rows("SELECT DISTINCT ON (id) * FROM dcs WHERE id IS NOT NULL ORDER BY id")}
    inbound = ws.rows("SELECT plant, dc, min(cost) AS cost, max(max_units) AS max_units FROM inbound_lanes GROUP BY 1, 2")
    outbound = ws.rows("SELECT dc, market, min(cost) AS cost FROM outbound_lanes GROUP BY 1, 2")
    weeks = [r["week"] for r in ws.rows("SELECT DISTINCT week FROM demand WHERE week IS NOT NULL ORDER BY 1")]
    if not weeks:
        raise DataError("The demand forecast has no weeks.")
    disruptions = ws.rows("SELECT * FROM disruptions") if ws.has("disruptions") else []
    disruptions = [d for d in disruptions if (d.get("status") or "active").lower() not in ("resolved", "closed", "inactive")]
    week = p.get("week")
    if week:
        from core import to_dt
        week = to_dt(week).date()
        week = max([w for w in weeks if w <= week], default=weeks[0])
    else:
        hit = [w for w in weeks if any(d["start"] and d["end"] and d["start"] <= w + timedelta(days=6) and d["end"] >= w for d in disruptions)]
        week = hit[0] if hit else weeks[0]
    scale = 1 + p["demand_change_pct"] / 100
    demand = ws.rows("SELECT market, product, sum(units) AS units, avg(penalty) AS penalty FROM demand WHERE week = ? GROUP BY 1, 2", [week])
    for d in demand:
        d["units"] = float(d["units"] or 0) * scale
        d["penalty"] = float(d["penalty"]) if d["penalty"] is not None else p["unmet_penalty"]
    products = sorted({c["product"] for c in caps} | {d["product"] for d in demand})
    names = {}
    if ws.has("products"):
        names = {r["id"]: r.get("name") or r["id"] for r in ws.rows("SELECT id, name FROM products")}
    plant_names = {r["id"]: r.get("name") or r["id"] for r in ws.rows("SELECT id, name FROM plants")}
    market_names = {}
    if ws.has("markets"):
        market_names = {r["id"]: r.get("name") or r["id"] for r in ws.rows("SELECT id, name FROM markets")}

    # disruption factors for the chosen week
    plant_loss = defaultdict(float)
    dc_loss = defaultdict(float)
    applied = []
    for d in disruptions:
        if not (d["start"] and d["end"] and d["start"] <= week + timedelta(days=6) and d["end"] >= week):
            continue
        loss = min(100.0, float(d["loss_pct"] or 0) + p["extra_loss_pct"])
        if d.get("plant"):
            plant_loss[d["plant"]] = max(plant_loss[d["plant"]], loss)
            applied.append({"disruption": d.get("type") or "Capacity loss", "where": plant_names.get(d["plant"], d["plant"]), "loss": loss})
        elif d.get("dc"):
            dc_loss[d["dc"]] = max(dc_loss[d["dc"]], loss)
            applied.append({"disruption": d.get("type") or "Capacity loss", "where": (dcs.get(d["dc"]) or {}).get("name") or d["dc"], "loss": loss})
    cap_scale = 1 + p["capacity_change_pct"] / 100

    def build(disrupted: bool):
        prob = pulp.LpProblem("supply_network", pulp.LpMinimize)
        make, ship_in, ship_out, unmet = {}, {}, {}, {}
        cap_cons, dc_cons, lane_cons = {}, {}, {}
        for c in caps:
            ub = float(c["max_units"] or 0) * cap_scale * ((1 - plant_loss[c["plant"]] / 100) if disrupted else 1)
            make[(c["plant"], c["product"])] = v = pulp.LpVariable(f"make_{len(make)}", lowBound=0)
            cap_cons[(c["plant"], c["product"])] = name = f"cap_{len(cap_cons)}"
            prob += v <= ub, name
        for ln in inbound:
            for pr in products:
                if (ln["plant"], pr) in make and ln["dc"] in dcs:
                    ship_in[(ln["plant"], ln["dc"], pr)] = pulp.LpVariable(f"in_{len(ship_in)}", lowBound=0)
        for ln in outbound:
            for pr in products:
                if ln["dc"] in dcs:
                    ship_out[(ln["dc"], ln["market"], pr)] = pulp.LpVariable(f"out_{len(ship_out)}", lowBound=0)
        for d in demand:
            unmet[(d["market"], d["product"])] = pulp.LpVariable(f"unmet_{len(unmet)}", lowBound=0)
        # plant balance
        for (pl, pr), v in make.items():
            prob += pulp.lpSum(s for (a, _, b), s in ship_in.items() if a == pl and b == pr) == v
        # DC balance per product + throughput
        for dc in dcs:
            for pr in products:
                ins = [s for (a, b, c), s in ship_in.items() if b == dc and c == pr]
                outs = [s for (a, b, c), s in ship_out.items() if a == dc and c == pr]
                if ins or outs:
                    prob += pulp.lpSum(ins) == pulp.lpSum(outs)
            thr = float(dcs[dc].get("throughput") or 0) * ((1 - dc_loss[dc] / 100) if disrupted else 1)
            outs = [s for (a, b, c), s in ship_out.items() if a == dc]
            if outs:
                dc_cons[dc] = name = f"thr_{len(dc_cons)}"
                prob += pulp.lpSum(outs) <= thr, name
        for ln in inbound:
            if ln.get("max_units"):
                ss = [s for (a, b, c), s in ship_in.items() if a == ln["plant"] and b == ln["dc"]]
                if ss:
                    lane_cons[(ln["plant"], ln["dc"])] = name = f"lane_{len(lane_cons)}"
                    prob += pulp.lpSum(ss) <= float(ln["max_units"]), name
        # ---- ontology rules (capacity buffers, dual sourcing, service level)
        rule_pen, rule_cons = [], defaultdict(list)  # [(rule, var, penalty)], rule id -> [constraint names]
        cap_ub = {}
        for c in caps:
            cap_ub[(c["plant"], c["product"])] = float(c["max_units"] or 0) * cap_scale * ((1 - plant_loss[c["plant"]] / 100) if disrupted else 1)

        def limit_rule(r, amount, cap, tag):
            pct = float(r["params"]["limit"]) / 100
            if r.get("severity") == "soft":
                over = pulp.LpVariable(f"rover_{len(rule_pen)}", lowBound=0)
                prob.addConstraint(over >= amount - pct * cap)
                rule_pen.append((r, over, float(r.get("penalty") or 0)))
            else:
                name = f"rule_{len(rule_cons[r['id']])}_{abs(hash(r['id'])) % 10**6}_{tag}"
                prob.addConstraint(amount <= pct * cap, name)
                rule_cons[r["id"]].append(name)

        for r in rule_list:
            k, S = r["kind"], subj(r)
            if k == "max_capacity_utilization":
                if S & {"capabilities", "plants", "products"} or not S:
                    for c in caps:
                        if R.matches(r, c) and (c["plant"], c["product"]) in make:
                            limit_rule(r, make[(c["plant"], c["product"])], cap_ub[(c["plant"], c["product"])], "cap")
                if "inbound_lanes" in S:
                    for ln in inbound:
                        ss = [s_ for (a, b, c_), s_ in ship_in.items() if a == ln["plant"] and b == ln["dc"]]
                        if ss and ln.get("max_units") and R.matches(r, ln):
                            limit_rule(r, pulp.lpSum(ss), float(ln["max_units"]), "lane")
                if "dcs" in S:
                    for dc in dcs:
                        outs = [s_ for (a, b, c_), s_ in ship_out.items() if a == dc]
                        if outs and R.matches(r, dcs[dc]):
                            thr = float(dcs[dc].get("throughput") or 0) * ((1 - dc_loss[dc] / 100) if disrupted else 1)
                            limit_rule(r, pulp.lpSum(outs), thr, "dc")
            elif k == "max_source_share":
                for pr in products:
                    srcs = [(pl, v) for (pl, prod), v in make.items() if prod == pr]
                    if len(srcs) < 2:
                        continue
                    total = pulp.lpSum(v for _, v in srcs)
                    for pl, v in srcs:
                        row = next((c for c in caps if c["plant"] == pl and c["product"] == pr), {})
                        if R.matches(r, row):
                            pct = float(r["params"]["limit"]) / 100
                            if r.get("severity") == "soft":
                                over = pulp.LpVariable(f"rover_{len(rule_pen)}", lowBound=0)
                                prob += over >= v - pct * total
                                rule_pen.append((r, over, float(r.get("penalty") or 0)))
                            else:
                                name = f"share_{len(rule_cons[r['id']])}_{abs(hash(r['id'])) % 10**6}"
                                prob += v <= pct * total, name
                                rule_cons[r["id"]].append(name)

        # demand
        dem_cons = {}
        for d in demand:
            ss = [s for (a, b, c), s in ship_out.items() if b == d["market"] and c == d["product"]]
            dem_cons[(d["market"], d["product"])] = name = f"dem_{len(dem_cons)}"
            prob += pulp.lpSum(ss) + unmet[(d["market"], d["product"])] == d["units"], name
        for r in rule_list:
            if r["kind"] != "min_fill_rate":
                continue
            pct = float(r["params"]["limit"]) / 100
            for d in demand:
                if not R.matches(r, d) or d["units"] <= 0:
                    continue
                allowed = (1 - pct) * d["units"]
                u = unmet[(d["market"], d["product"])]
                if r.get("severity") == "soft":
                    short = pulp.LpVariable(f"rshort_{len(rule_pen)}", lowBound=0)
                    prob += short >= u - allowed
                    rule_pen.append((r, short, float(r.get("penalty") or 0)))
                else:
                    name = f"fill_{len(rule_cons[r['id']])}_{abs(hash(r['id'])) % 10**6}"
                    prob += u <= allowed, name
                    rule_cons[r["id"]].append(name)
        unit_cost = {(c["plant"], c["product"]): float(c["unit_cost"] or 0) for c in caps}
        in_cost = {(ln["plant"], ln["dc"]): float(ln["cost"] or 0) for ln in inbound}
        out_cost = {(ln["dc"], ln["market"]): float(ln["cost"] or 0) for ln in outbound}
        handling = {dc: float(dcs[dc].get("handling_cost") if dcs[dc].get("handling_cost") is not None else p["default_handling"]) for dc in dcs}
        penalty = {(d["market"], d["product"]): d["penalty"] for d in demand}
        prob += (pulp.lpSum(unit_cost[k] * v for k, v in make.items())
                 + pulp.lpSum(in_cost[(a, b)] * s for (a, b, c), s in ship_in.items())
                 + pulp.lpSum((handling[a] + out_cost[(a, b)]) * s for (a, b, c), s in ship_out.items())
                 + pulp.lpSum(penalty[k] * u for k, u in unmet.items())
                 + pulp.lpSum(pen * v for _, v, pen in rule_pen))
        costs = dict(unit_cost=unit_cost, in_cost=in_cost, out_cost=out_cost, handling=handling, penalty=penalty)
        return prob, dict(make=make, ship_in=ship_in, ship_out=ship_out, unmet=unmet, cap=cap_cons, dc=dc_cons,
                          lane=lane_cons, dem=dem_cons, costs=costs, rule_pen=rule_pen, rule_cons=rule_cons)

    tl, gap = float(opts.get("timeLimit", 30)), float(opts.get("gapRel", 0.0))
    ref_prob, ref = build(False)
    ref_stats = solve(ref_prob, tl, gap, mip=False)
    prob, m = build(True)
    build_ms = (time.perf_counter() - t0) * 1000
    c = m["costs"]
    prod_e = pulp.lpSum(c["unit_cost"][k] * v for k, v in m["make"].items())
    log_e = (pulp.lpSum(c["in_cost"][(a, b)] * v for (a, b, _), v in m["ship_in"].items())
             + pulp.lpSum((c["handling"][a] + c["out_cost"][(a, b)]) * v for (a, b, _), v in m["ship_out"].items()))
    unmet_e = pulp.lpSum(m["unmet"].values())
    total_dem = sum(d["units"] for d in demand) or 1.0
    terms = {
        "total_cost": prod_e + log_e + pulp.lpSum(c["penalty"][k] * u for k, u in m["unmet"].items())
                      + pulp.lpSum(pen * v for _, v, pen in m["rule_pen"]),
        "unmet_units": unmet_e,
        "fill_rate_pct": 100.0 - (100.0 / total_dem) * unmet_e,
        "logistics_cost": log_e,
        "production_cost": prod_e,
        "operating_cost": prod_e + log_e,
    }
    stats, objective = optimize(prob, SPEC, terms, opts.get("objective"), tl, gap, mip=False)
    if stats.get("failedStep") or stats["status"] != "Optimal":
        why = "the targets can't all be met" if objective["targets"] else f"the solver returned {stats['status']}"
        return {"stats": stats, "objectiveReport": objective,
                "warnings": warnings + [f"The solver stopped at \"{stats.get('failedStep', 'the objective')}\": {why}. Loosen a target or a lever."]}

    def cost_parts(make, ship_in, ship_out, unmet, costs, vals):
        prod = sum(costs["unit_cost"][k] * vals(v) for k, v in make.items())
        freight = sum(costs["in_cost"][(a, b)] * vals(s) for (a, b, c), s in ship_in.items())
        outb = sum(costs["out_cost"][(a, b)] * vals(s) for (a, b, c), s in ship_out.items())
        hand = sum(costs["handling"][a] * vals(s) for (a, b, c), s in ship_out.items())
        lost = sum(costs["penalty"][k] * vals(u) for k, u in unmet.items())
        return {"production": prod, "inbound": freight, "outbound": outb, "handling": hand, "unmet": lost,
                "total": prod + freight + outb + hand + lost}

    opt = cost_parts(m["make"], m["ship_in"], m["ship_out"], m["unmet"], m["costs"], value)
    noref = cost_parts(ref["make"], ref["ship_in"], ref["ship_out"], ref["unmet"], ref["costs"], value)

    # baseline: keep the no-disruption flows, scale down what passes through disrupted sites; the rest is lost
    keep_in = {}
    for (a, b, c), s in ref["ship_in"].items():
        keep_in[(a, b, c)] = value(s) * (1 - plant_loss[a] / 100)
    base_out = {}
    for (a, b, c), s in ref["ship_out"].items():
        base_out[(a, b, c)] = value(s)
    # inbound shortfall at each DC/product propagates proportionally to its outbound flows; then DC throughput loss
    for dc in dcs:
        for pr in products:
            planned_in = sum(value(s) for (a, b, c), s in ref["ship_in"].items() if b == dc and c == pr)
            kept_in = sum(v for (a, b, c), v in keep_in.items() if b == dc and c == pr)
            ratio = (kept_in / planned_in) if planned_in > 1e-9 else 1.0
            ratio *= (1 - dc_loss[dc] / 100)
            for k in [k for k in base_out if k[0] == dc and k[2] == pr]:
                base_out[k] *= ratio
    base_make = {k: value(v) * (1 - plant_loss[k[0]] / 100) for k, v in ref["make"].items()}
    base_unmet = {}
    for d in demand:
        served = sum(v for (a, b, c), v in base_out.items() if b == d["market"] and c == d["product"])
        base_unmet[(d["market"], d["product"])] = max(0.0, d["units"] - served)
    base = cost_parts(base_make, keep_in, base_out, base_unmet, m["costs"], lambda v: v)

    total_demand = sum(d["units"] for d in demand)
    unmet_opt = sum(value(u) for u in m["unmet"].values())
    unmet_base = sum(base_unmet.values())
    kpis = [
        kpi("total_cost", "Total cost (incl. lost margin)", base["total"], opt["total"], "$", fmt="currency"),
        kpi("fill_rate", "Demand filled", 100 * (1 - unmet_base / total_demand) if total_demand else None,
            100 * (1 - unmet_opt / total_demand) if total_demand else None, "%", better="higher", fmt="percent"),
        kpi("unmet_units", "Units not delivered", unmet_base, unmet_opt),
        kpi("logistics_cost", "Freight + handling + delivery", base["inbound"] + base["outbound"] + base["handling"],
            opt["inbound"] + opt["outbound"] + opt["handling"], "$", fmt="currency"),
        kpi("production_cost", "Production cost", base["production"], opt["production"], "$", fmt="currency", better="neutral"),
        kpi("no_disruption_cost", "Cost if nothing had happened", noref["total"], noref["total"], "$", better="neutral", fmt="currency"),
    ]
    # production plan
    prod_rows = []
    for c in sorted(caps, key=lambda c: (c["plant"], c["product"])):
        k = (c["plant"], c["product"])
        cap_full = float(c["max_units"] or 0) * cap_scale
        cap_now = cap_full * (1 - plant_loss[c["plant"]] / 100)
        made = value(m["make"][k])
        prod_rows.append({"plant": plant_names.get(c["plant"], c["plant"]), "product": names.get(c["product"], c["product"]),
                          "capacity": round(cap_now), "planned": round(value(ref["make"][k])), "baseline": round(base_make[k]),
                          "optimized": round(made), "utilization": round(100 * made / cap_now, 1) if cap_now else None})
    # lanes
    flow_rows = []
    agg = defaultdict(float)
    for (a, b, c), s in m["ship_in"].items():
        v = value(s)
        if v > 0.5:
            agg[("Plant → DC", plant_names.get(a, a), (dcs.get(b) or {}).get("name") or b)] += v
    for (a, b, c), s in m["ship_out"].items():
        v = value(s)
        if v > 0.5:
            agg[("DC → market", (dcs.get(a) or {}).get("name") or a, market_names.get(b, b))] += v
    ref_agg = defaultdict(float)
    for (a, b, c), s in ref["ship_in"].items():
        ref_agg[("Plant → DC", plant_names.get(a, a), (dcs.get(b) or {}).get("name") or b)] += value(s)
    for (a, b, c), s in ref["ship_out"].items():
        ref_agg[("DC → market", (dcs.get(a) or {}).get("name") or a, market_names.get(b, b))] += value(s)
    for k in sorted(set(agg) | {k for k, v in ref_agg.items() if v > 0.5}):
        flow_rows.append({"leg": k[0], "from": k[1], "to": k[2], "planned": round(ref_agg.get(k, 0)), "optimized": round(agg.get(k, 0)),
                          "change": round(agg.get(k, 0) - ref_agg.get(k, 0))})
    unmet_rows = []
    for d in demand:
        u = value(m["unmet"][(d["market"], d["product"])])
        bu = base_unmet[(d["market"], d["product"])]
        if u > 0.5 or bu > 0.5:
            unmet_rows.append({"market": market_names.get(d["market"], d["market"]), "product": names.get(d["product"], d["product"]),
                               "demand": round(d["units"]), "baseline_unmet": round(bu), "optimized_unmet": round(u),
                               "penalty": d["penalty"]})
    # shadow prices
    shadow = []
    for (pl, pr), cname in m["cap"].items():
        pi = prob.get_constraint_by_name(cname).pi
        if pi is not None and abs(pi) > 1e-6:
            shadow.append({"constraint": f"Capacity of {names.get(pr, pr)} at {plant_names.get(pl, pl)}", "kind": "Plant capacity",
                           "value": round(-pi, 2), "meaning": f"Each extra unit/week of capacity lowers cost by ${-pi:,.2f}"})
    for dc, cname in m["dc"].items():
        pi = prob.get_constraint_by_name(cname).pi
        if pi is not None and abs(pi) > 1e-6:
            shadow.append({"constraint": f"Throughput of {(dcs.get(dc) or {}).get('name') or dc}", "kind": "DC throughput",
                           "value": round(-pi, 2), "meaning": f"Each extra unit/week through this DC lowers cost by ${-pi:,.2f}"})
    for (pl, dc), cname in m["lane"].items():
        pi = prob.get_constraint_by_name(cname).pi
        if pi is not None and abs(pi) > 1e-6:
            shadow.append({"constraint": f"Lane {plant_names.get(pl, pl)} → {(dcs.get(dc) or {}).get('name') or dc}", "kind": "Lane capacity",
                           "value": round(-pi, 2), "meaning": f"Each extra unit/week on this lane lowers cost by ${-pi:,.2f}"})
    shadow.sort(key=lambda r: -r["value"])
    # utilization chart per plant
    util = defaultdict(lambda: {"capacity": 0.0, "planned": 0.0, "optimized": 0.0})
    for r, c in zip(prod_rows, sorted(caps, key=lambda c: (c["plant"], c["product"]))):
        u = util[plant_names.get(c["plant"], c["plant"])]
        u["capacity"] += r["capacity"]
        u["planned"] += r["planned"]
        u["optimized"] += r["optimized"]
    insights = []
    if base["total"] > opt["total"]:
        insights.append(f"Re-planning saves ${base['total'] - opt['total']:,.0f} for the week of {week:%b %d} versus keeping the original plan "
                        f"(${opt['total']:,.0f} vs ${base['total']:,.0f}).")
    insights.append(f"Demand filled rises from {100 * (1 - unmet_base / total_demand):.1f}% to {100 * (1 - unmet_opt / total_demand):.1f}%." if total_demand else "")
    if shadow:
        top = shadow[0]
        insights.append(f"Most valuable bottleneck: {top['constraint']} (${top['value']:,.2f} per extra unit).")
    moved = sorted([r for r in flow_rows if r["leg"] == "Plant → DC" and r["change"] > 0], key=lambda r: -r["change"])[:2]
    for r in moved:
        insights.append(f"Shift {r['change']:,} units/week onto {r['from']} → {r['to']}.")
    rule_rows = []
    for r in rule_list:
        names = m["rule_cons"].get(r["id"], [])
        binding = sum(1 for n in names if n in prob.constraints and abs(prob.constraints[n].slack or 0) < 1e-6)
        over = sum(value(v) for rr, v, _ in m["rule_pen"] if rr["id"] == r["id"])
        src = (r.get("params") or {}).get("limitSource")
        rule_rows.append({"rule": r.get("name") + (f" (when {R.describe_when(r)})" if R.describe_when(r) else ""),
                          "citation": r.get("citation") or "", "limit": f"{float(r['params']['limit']):g} %",
                          "source": src or "Typed in the rule", "severity": r.get("severity") or "hard",
                          "applies_to": ", ".join(sorted(subj(r))) or "plants",
                          "binding": binding, "over": round(over, 1)})
        if src:
            insights.append(f"\"{r['name']}\" takes its limit ({float(r['params']['limit']):g} %) from {src}.")
        if binding:
            insights.append(f"\"{r['name']}\" is binding on {binding} place(s): relaxing it would lower cost.")
    insights = [i for i in insights if i]
    return {
        "kpis": kpis,
        "tables": [
            *([table("rules", "Ontology rules applied", [("rule", "Rule", "string"), ("citation", "Citation", "string"), ("limit", "Limit", "string"),
                                                         ("source", "Limit from", "string"), ("severity", "Severity", "string"),
                                                         ("applies_to", "Applies to", "string"), ("binding", "Binding constraints", "integer"),
                                                         ("over", "Units over / short (soft)", "number")], rule_rows,
                     note="Rules come from the product's certified ontology. Binding = the plan sits exactly at the limit there.")]
              if rule_list else []),
            table("production", "Production plan", [("plant", "Plant", "string"), ("product", "Product", "string"),
                                                     ("capacity", "Capacity this week", "integer"), ("planned", "Original plan", "integer"),
                                                     ("baseline", "Kept plan after disruption", "integer"), ("optimized", "Re-plan", "integer"),
                                                     ("utilization", "Utilization %", "number")], prod_rows),
            table("flows", "Lane flows (units/week)", [("leg", "Leg", "string"), ("from", "From", "string"), ("to", "To", "string"),
                                                        ("planned", "Original plan", "integer"), ("optimized", "Re-plan", "integer"),
                                                        ("change", "Change", "integer")], flow_rows),
            table("unmet", "Demand not delivered", [("market", "Market", "string"), ("product", "Product", "string"), ("demand", "Demand", "integer"),
                                                    ("baseline_unmet", "Kept plan: short", "integer"), ("optimized_unmet", "Re-plan: short", "integer"),
                                                    ("penalty", "Lost margin / unit", "currency")], unmet_rows,
                  "Markets that would go short."),
            table("shadow_prices", "Bottlenecks (shadow prices)", [("constraint", "Constraint", "string"), ("kind", "Kind", "string"),
                                                                    ("value", "Value of +1 unit", "currency"), ("meaning", "Meaning", "string")], shadow,
                  "From the LP duals: what one more unit of each binding capacity is worth this week."),
            table("disruptions", "Disruptions applied", [("disruption", "Disruption", "string"), ("where", "Where", "string"),
                                                          ("loss", "Capacity lost %", "number")], applied),
        ],
        "charts": [{"kind": "bars", "key": "plant_utilization", "title": "Plant output vs capacity this week", "unit": "units",
                    "categories": list(util.keys()),
                    "series": [{"name": "Capacity after disruption", "values": [round(v["capacity"]) for v in util.values()], "role": "reference"},
                               {"name": "Original plan", "values": [round(v["planned"]) for v in util.values()], "role": "baseline"},
                               {"name": "Re-plan", "values": [round(v["optimized"]) for v in util.values()], "role": "optimized"}]}],
        "insights": insights,
        "warnings": warnings,
        "context": {"week": week.isoformat(), "weeks": [w.isoformat() for w in weeks]},
        "objective": {"baseline": base["total"], "optimized": opt["total"], "unit": "$", "sense": "min", "label": "Total weekly cost"},
        "stats": {**stats, "buildMs": round(build_ms, 1), "referenceObjective": ref_stats.get("objective")},
        "objectiveReport": objective,
    }
