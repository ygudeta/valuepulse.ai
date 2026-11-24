"""Small hand-checkable cases for each template (run: .venv/bin/python -m pytest -q tests)."""
import base64
import io
import sys
from datetime import datetime
from pathlib import Path

import pyarrow as pa

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from main import SolveRequest, solve  # noqa: E402


def rows(cols, data):
    return {"columns": cols, "rows": data}


def test_airline_spare_covers_aog_and_respects_closure():
    d = "2026-12-15T"
    flights = rows(["id", "number", "origin", "destination", "departure", "arrival", "passengers", "aircraft"], [
        [1, "F1", "AAA", "BBB", d + "08:00:00", d + "09:00:00", 100, "T1"],
        [2, "F2", "BBB", "AAA", d + "10:00:00", d + "11:00:00", 100, "T1"],
        [3, "F3", "AAA", "CCC", d + "08:30:00", d + "09:30:00", 50, "T2"],
    ])
    aircraft = rows(["id", "fleet_type", "seats", "base"], [["T1", "A", 150, "AAA"], ["T2", "A", 150, "AAA"], ["S1", "A", 150, "AAA"]])
    disruptions = rows(["type", "airport", "aircraft", "start", "end"], [
        ["Aircraft AOG", "AAA", "T1", d + "00:00:00", d + "23:59:00"],
        ["Weather ground stop", "CCC", None, d + "09:00:00", d + "10:00:00"],
    ])
    r = solve(SolveRequest(template="aircraft_recovery", datasets={"flights": flights, "aircraft": aircraft, "disruptions": disruptions},
                           options={"timeLimit": 10}))
    assert r["status"] == "optimal", r
    dec = {x["flight"]: x for x in r["tables"][0]["rows"]}
    # T1 is out all day: the spare S1 flies its rotation, nothing is cancelled
    assert dec["F1"]["tail"] == "S1" and dec["F2"]["tail"] == "S1"
    # CCC is closed 09:00-10:00, so F3 (arrives 09:30) must arrive at 10:00 or later
    assert dec["F3"]["action"] != "Cancel" and dec["F3"]["delay"] >= 30
    base = {k["key"]: k for k in r["kpis"]}
    assert base["cancelled"]["optimized"] == 0 and base["cancelled"]["baseline"] == 2


def test_supply_lp_shadow_price_on_binding_capacity():
    def b64(t):
        s = io.BytesIO()
        w = pa.ipc.new_stream(s, t.schema)
        w.write_table(t)
        w.close()
        return base64.b64encode(s.getvalue()).decode()
    ds = {
        "plants": {"arrow": b64(pa.table({"ID": ["P1", "P2"]})), "mapping": {"id": "ID"}},
        "capabilities": {"arrow": b64(pa.table({"P": ["P1", "P2"], "X": ["x", "x"], "C": [1.0, 5.0], "M": [100, 1000]})),
                         "mapping": {"plant": "P", "product": "X", "unit_cost": "C", "max_units": "M"}},
        "dcs": {"arrow": b64(pa.table({"D": ["D1"], "T": [10000]})), "mapping": {"id": "D", "throughput": "T"}},
        "demand": {"arrow": b64(pa.table({"m": ["M"], "p": ["x"], "w": [datetime(2026, 12, 7)], "u": [150], "pen": [100.0]})),
                   "mapping": {"market": "m", "product": "p", "week": "w", "units": "u", "penalty": "pen"}},
        "inbound_lanes": {"arrow": b64(pa.table({"p": ["P1", "P2"], "d": ["D1", "D1"], "c": [0.0, 0.0]})), "mapping": {"plant": "p", "dc": "d", "cost": "c"}},
        "outbound_lanes": {"arrow": b64(pa.table({"d": ["D1"], "m": ["M"], "c": [0.0]})), "mapping": {"dc": "d", "market": "m", "cost": "c"}},
    }
    r = solve(SolveRequest(template="supply_network", datasets=ds, params={"default_handling": 0}))
    assert r["status"] == "optimal", r
    # 100 units at $1 from P1 (capacity binds), 50 at $5 from P2 -> 350; one more unit at P1 saves $4
    assert abs(r["objective"]["optimized"] - 350) < 1e-6
    shadow = {x["constraint"]: x["value"] for x in next(t for t in r["tables"] if t["key"] == "shadow_prices")["rows"]}
    assert abs(shadow["Capacity of x at P1"] - 4.0) < 1e-6


def test_shift_scheduling_covers_demand_and_respects_time_off():
    emps = rows(["id", "name", "location", "role", "wage", "max_hours"], [["1", "A", "S", "R", 10, 40], ["2", "B", "S", "R", 20, 40]])
    shifts = rows(["id", "start_hour", "end_hour"], [["M", 9, 13]])
    demand = rows(["location", "role", "date", "hour", "required"], [["S", "R", "2026-12-14", h, 1] for h in range(9, 13)]
                  + [["S", "R", "2026-12-15", h, 1] for h in range(9, 13)])
    off = rows(["employee", "date"], [["1", "2026-12-15"]])
    r = solve(SolveRequest(template="shift_scheduling", datasets={"employees": emps, "shifts": shifts, "demand": demand, "time_off": off}))
    assert r["status"] == "optimal", r
    roster = {(x["date"], x["employee"]) for x in r["tables"][0]["rows"]}
    # cheap A works Monday; A is off Tuesday so B covers it; no understaffing
    assert roster == {("2026-12-14", "A"), ("2026-12-15", "B")}
    assert {k["key"]: k for k in r["kpis"]}["understaffed_hours"]["optimized"] == 0


def test_missing_required_field_is_a_data_error():
    r = solve(SolveRequest(template="shift_scheduling", datasets={"employees": rows(["id"], [["1"]])}))
    assert r["status"] == "data_error"


AIRLINE_DAY = "2026-12-15T"


def _airline_case():
    d = AIRLINE_DAY
    flights = rows(["id", "number", "origin", "destination", "departure", "arrival", "passengers", "aircraft"], [
        [1, "F1", "AAA", "BBB", d + "08:00:00", d + "09:00:00", 10, "T1"],
        [3, "F3", "BBB", "AAA", d + "10:00:00", d + "11:00:00", 10, "T1"],
        [2, "F2", "AAA", "CCC", d + "08:00:00", d + "09:00:00", 200, "T2"],
    ])
    # T2 is out all day: F2 can only fly on T1 after it is back at 11:45 (a ~4h delay), or be cancelled
    aircraft = rows(["id", "fleet_type", "seats"], [["T1", "A", 250], ["T2", "A", 250]])
    disruptions = rows(["type", "aircraft", "start", "end"], [["Aircraft AOG", "T2", d + "00:00:00", d + "23:59:00"]])
    return {"flights": flights, "aircraft": aircraft, "disruptions": disruptions}


def test_objective_single_kpi_and_priority_change_the_plan():
    cheap = solve(SolveRequest(template="aircraft_recovery", datasets=_airline_case(), options={"timeLimit": 10},
                               params={"cancel_cost": 1, "delay_cost": 100}))
    k = {x["key"]: x for x in cheap["kpis"]}
    assert k["cancelled"]["optimized"] >= 1  # cancelling is nearly free, delaying is expensive
    fewer = solve(SolveRequest(template="aircraft_recovery", datasets=_airline_case(), options={"timeLimit": 10},
                               params={"cancel_cost": 1, "delay_cost": 100},
                               objective={"mode": "priority", "steps": [{"kpi": "cancellations"}]}))
    assert fewer["status"] == "optimal", fewer
    assert {x["key"]: x for x in fewer["kpis"]}["cancelled"]["optimized"] == 0  # the KPI beats the prices
    assert [s["kpi"] for s in fewer["objectiveReport"]["steps"]] == ["cancellations", "total_cost"]  # cheapest tie-break


def test_objective_targets_bind_and_infeasible_targets_are_reported():
    capped = solve(SolveRequest(template="aircraft_recovery", datasets=_airline_case(), options={"timeLimit": 10},
                                objective={"mode": "weighted", "targets": [{"kpi": "pax_delay_minutes", "op": "<=", "value": 0}]}))
    t = capped["objectiveReport"]["targets"][0]
    assert t["met"] and t["achieved"] == 0
    impossible = solve(SolveRequest(template="aircraft_recovery", datasets=_airline_case(), options={"timeLimit": 10},
                                    objective={"targets": [{"kpi": "pax_delay_minutes", "op": "<=", "value": 0},
                                                           {"kpi": "cancellations", "op": "<=", "value": 0}]}))
    assert impossible["status"] == "infeasible"
    assert impossible["objectiveReport"]["targets"][0]["met"] is None


def test_unknown_kpi_is_rejected():
    r = solve(SolveRequest(template="aircraft_recovery", datasets=_airline_case(), objective={"mode": "single", "kpi": "profit"}))
    assert r["status"] == "data_error" and "profit" in r["error"]
