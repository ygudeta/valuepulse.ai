"""Decision rules (FAA Part 117 pack) and the crew recovery template."""
from datetime import datetime, timedelta

import rules as R
from main import SolveRequest, solve

FAA_PACK = next(p for p in R.PACKS if p["id"] == "faa-part-117")
FAA = {r["id"].split(".")[1]: r for r in FAA_PACK["rules"]}
D = datetime(2026, 12, 15)


def leg(i, dep_h, minutes, typ="A321"):
    s = D + timedelta(hours=dep_h)
    return R.Task(str(i), s, s + timedelta(minutes=minutes), minutes, typ)


def test_table_b_depends_on_report_time_and_segments():
    p = FAA["fdp-table-b"]["params"]
    assert R._lookup(p, D + timedelta(hours=8), 2) == 14
    assert R._lookup(p, D + timedelta(hours=8), 5) == 12.5
    assert R._lookup(p, D + timedelta(hours=2), 1) == 9
    # report 06:00, 4 legs, release 19:00: 13 h > 12 h limit
    duty = R.Duty([leg(1, 7, 120), leg(2, 10, 120), leg(3, 13, 120), leg(4, 17, 120)])
    assert R.check(FAA["fdp-table-b"], duty, R.Person("p")).startswith("duty 13.0 h > 12 h")


def test_rest_rolling_time_off_and_qualification():
    duty = R.Duty([leg(1, 7, 120)])  # report 06:00
    late = R.Person("p", {"A321"}, [(D - timedelta(hours=10), D - timedelta(hours=2), 300)])  # released 22:00
    assert "only 8.0 h rest" in R.check(FAA["rest-10h"], duty, late)
    heavy = R.Person("p", {"A321"}, [(D - timedelta(days=k, hours=-6), D - timedelta(days=k, hours=-16), 450) for k in range(1, 28, 2)])
    assert "flight/task hours in 672 h > 100" in R.check(FAA["flight-100-672"], duty, heavy)
    daily = R.Person("p", {"A321"}, [(D - timedelta(days=k) + timedelta(hours=8), D - timedelta(days=k) + timedelta(hours=16), 300) for k in range(1, 8)])
    assert "needs 30 h" in R.check(FAA["off-30-168"], duty, daily)
    assert R.check(FAA["type-rating"], duty, R.Person("p", {"B737-900"})) == "not qualified on A321"
    assert R.check(FAA["type-rating"], duty, R.Person("p", {"A321"})) is None


def _crew_case():
    t = lambda h: (D + timedelta(hours=h)).isoformat()
    rows = lambda cols, data: {"columns": cols, "rows": data}
    return {
        "flights": rows(["id", "number", "origin", "destination", "departure", "arrival", "block_minutes", "tail", "passengers"],
                        [["1", "VP1", "ATL", "BOS", t(8), t(10.5), 150, "N1", 150], ["2", "VP2", "BOS", "ATL", t(11.5), t(14), 150, "N1", 140]]),
        "aircraft": rows(["tail", "type"], [["N1", "A321"]]),
        "crew": rows(["id", "name", "position", "station", "status", "hourly_pay"],
                     [["c1", "Sick Captain", "CA", "ATL", "Line", 300], ["f1", "Line FO", "FO", "ATL", "Line", 180],
                      ["r1", "Tired Reserve", "CA", "ATL", "Reserve", 250], ["r2", "Fresh Reserve", "CA", "ATL", "Reserve", 320]]),
        "qualifications": rows(["crew", "aircraft_type"], [["c1", "A321"], ["f1", "A321"], ["r1", "A321"], ["r2", "A321"]]),
        "assignments": rows(["flight", "crew", "position"], [["1", "c1", "CA"], ["2", "c1", "CA"], ["1", "f1", "FO"], ["2", "f1", "FO"]]),
        "history": rows(["crew", "report", "release", "work_minutes"], [["r1", t(-11), t(-2), 300]]),  # released 22:00: 5 h rest at 07:00
        "unavailability": rows(["crew", "start", "end", "reason"], [["c1", t(0), t(23.9), "Sick call"]]),
    }


def test_crew_recovery_uses_the_legal_reserve_and_reports_rules():
    r = solve(SolveRequest(template="crew_recovery", datasets=_crew_case(), rules=FAA_PACK["rules"]))
    assert r["status"] == "optimal", r
    plan = r["tables"][0]["rows"]
    assert [x["pilot"] for x in plan] == ["Fresh Reserve"]  # the cheaper reserve hasn't had 10 h rest
    rest = next(x for x in r["tables"][2]["rows"] if x["rule"].startswith("10 hours rest"))
    assert rest["candidates_removed"] >= 1
    k = {x["key"]: x for x in r["kpis"]}
    assert k["cancellations"]["optimized"] == 0 and k["illegal_avoided"]["baseline"] >= 1


def test_crew_recovery_without_rules_warns():
    r = solve(SolveRequest(template="crew_recovery", datasets=_crew_case(), rules=[]))
    assert any("NOT checked" in w for w in r["warnings"])
    assert [x["pilot"] for x in r["tables"][0]["rows"]] == ["Tired Reserve"]


LABOR = next(p for p in R.PACKS if p["id"] == "labor-company")["rules"]


def _shift_case(days=7):
    rows = lambda cols, data: {"columns": cols, "rows": data}
    dates = [f"2026-12-{14 + i:02d}" for i in range(days)]
    return {
        "employees": rows(["id", "name", "location", "role", "wage", "max_hours"], [["1", "A", "S", "R", 10, 60], ["2", "B", "S", "R", 30, 60]]),
        "shifts": rows(["id", "start_hour", "end_hour"], [["D", 8, 16]]),
        "demand": rows(["location", "role", "date", "hour", "required"], [["S", "R", d, h, 1] for d in dates for h in range(8, 16)]),
    }


def test_shift_rules_cap_days_and_charge_overtime():
    # without rules the cheap employee works all 7 days (legacy max_days default 5 still applies)
    rules = [dict(r) for r in LABOR]
    r = solve(SolveRequest(template="shift_scheduling", datasets=_shift_case(), rules=rules))
    assert r["status"] == "optimal", r
    days = {x["employee"]: x["days"] for x in r["tables"][2]["rows"]}
    assert days["A"] <= 5 and days["A"] + days["B"] == 7  # max 5 working days per week (hard)
    rt = {x["rule"]: x for x in r["tables"][-1]["rows"]}
    assert rt["Max working days per week"]["at_limit"] >= 1
    # a 4-day limit from data replaces the typed 5
    rules2 = [dict(x, params=dict(x["params"])) for x in rules]
    wd = next(x for x in rules2 if x["id"].endswith("workdays-week"))
    wd["params"]["limitFrom"] = {"entityName": "Labor Policy", "attribute": "Max workdays"}
    r2 = solve(SolveRequest(template="shift_scheduling", datasets=_shift_case(), rules=rules2,
                            ruleInputs={wd["id"]: {"columns": ["value"], "rows": [[4]]}}))
    days2 = {x["employee"]: x["days"] for x in r2["tables"][2]["rows"]}
    assert max(days2.values()) <= 4  # 2 people x 4 days cover at most 8 of the 7 days
    assert any("takes its limit (4) from Labor Policy · Max workdays" in i for i in r2["insights"])


def test_rule_limit_from_data_without_value_is_a_data_error():
    rules = [dict(r, params=dict(r["params"])) for r in LABOR if r["id"].endswith("workdays-week")]
    rules[0]["params"]["limitFrom"] = {"entityName": "Labor Policy", "attribute": "Max workdays"}
    r = solve(SolveRequest(template="shift_scheduling", datasets=_shift_case(), rules=rules,
                           ruleInputs={rules[0]["id"]: {"columns": ["value"], "rows": [[None]]}}))
    assert r["status"] == "data_error" and "has no value" in r["error"]


SUPPLY = {r["id"].split(".")[1]: r for r in next(p for p in R.PACKS if p["id"] == "supply-company")["rules"]}


def _supply_case():
    rows = lambda cols, data: {"columns": cols, "rows": data}
    return {
        "plants": rows(["id", "name"], [["P1", "Cheap"], ["P2", "Dear"]]),
        "capabilities": rows(["plant", "product", "unit_cost", "max_units"], [["P1", "X", 1, 1000], ["P2", "X", 5, 1000]]),
        "dcs": rows(["id", "throughput", "handling_cost"], [["D", 5000, 0]]),
        "inbound_lanes": rows(["plant", "dc", "cost", "max_units"], [["P1", "D", 0, 5000], ["P2", "D", 0, 5000]]),
        "outbound_lanes": rows(["dc", "market", "cost"], [["D", "M", 0]]),
        "demand": rows(["market", "product", "week", "units", "penalty"], [["M", "X", "2026-12-07", 100, 100]]),
    }


def test_supply_dual_sourcing_and_buffer_rules():
    plain = solve(SolveRequest(template="supply_network", datasets=_supply_case()))
    prod = {(x["plant"]): x["optimized"] for x in plain["tables"][0]["rows"]}
    assert prod.get("Cheap") == 100  # everything from the cheap plant
    share = dict(SUPPLY["dual-sourcing"], subjects=["capabilities"])
    r = solve(SolveRequest(template="supply_network", datasets=_supply_case(), rules=[share]))
    assert r["status"] == "optimal", r
    prod = {x["plant"]: x["optimized"] for x in r["tables"][1]["rows"]}  # rules table first, then production
    assert prod["Cheap"] == 70 and prod["Dear"] == 30
    rt = r["tables"][0]["rows"][0]
    assert rt["binding"] >= 1
    # a condition that matches nothing leaves the plan alone
    share2 = dict(share, params=dict(share["params"], when=[{"field": "x_product", "templateField": "product", "op": "=", "value": "Y"}]))
    r2 = solve(SolveRequest(template="supply_network", datasets=_supply_case(), rules=[share2]))
    assert {x["plant"]: x["optimized"] for x in r2["tables"][1]["rows"]}["Cheap"] == 100
