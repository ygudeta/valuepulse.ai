#!/usr/bin/env python3
"""Seed the DecisionIQ sample databases (deterministic, seed 20261122).

  SQL Server  airline_recovery   one operating day (2026-12-15) of a hub-and-spoke airline + active disruptions
  Oracle      SUPPLY_CHAIN       plants -> distribution centers -> markets, 4 weeks of demand + a plant fire
  MySQL       retail_workforce   3 stores, 66 employees, a holiday week of hourly staffing demand

Every table has a primary key and declared foreign keys so the ontology generator can find relationships.
Re-running drops and recreates the three databases/schemas (nothing else is touched).

  python3 seed_decisioniq.py            # all three
  python3 seed_decisioniq.py airline    # one of: airline, crew, supply, retail
  python3 seed_decisioniq.py crew       # crew tables only (keeps the flight tables)
"""
from __future__ import annotations

import math
import os
import random
import sys
from datetime import date, datetime, timedelta
from pathlib import Path

HOME = Path.home()
# Laptop defaults (~/local-databases/.env, published ports on 127.0.0.1); setup.sh --with-samples sets VP_SAMPLES_DIR and
# SAMPLES_* to the compose services instead (see load_bird.py).
BASE = Path(os.environ.get("VP_SAMPLES_DIR") or HOME / "local-databases")
ENV: dict[str, str] = {}
if (BASE / ".env").exists():
    for line in (BASE / ".env").read_text().splitlines():
        if line and not line.startswith("#") and "=" in line:
            k, v = line.split("=", 1)
            ENV[k] = v
else:
    ENV = dict(os.environ)


def _addr(var: str, default: str) -> tuple[str, int]:
    host, _, port = (os.environ.get(var) or default).rpartition(":")
    return host, int(port)


MY_HOST, MY_PORT = _addr("SAMPLES_MYSQL", "127.0.0.1:3307")
MS_HOST, MS_PORT = _addr("SAMPLES_MSSQL", "127.0.0.1:1433")
ORA_HOST, ORA_PORT = _addr("SAMPLES_ORACLE", "127.0.0.1:1521")

SEED = 20261122


# ---------------------------------------------------------------- helpers
def miles(a: tuple[float, float], b: tuple[float, float]) -> float:
    lat1, lon1, lat2, lon2 = map(math.radians, (*a, *b))
    h = math.sin((lat2 - lat1) / 2) ** 2 + math.cos(lat1) * math.cos(lat2) * math.sin((lon2 - lon1) / 2) ** 2
    return 3958.8 * 2 * math.asin(math.sqrt(h))


# ================================================================ AIRLINE (SQL Server)
AIRPORTS = [
    # code, name, city, state, lat, lon, hub, min turn
    ("ATL", "Hartsfield-Jackson Atlanta International", "Atlanta", "GA", 33.64, -84.43, 1, 45),
    ("DTW", "Detroit Metropolitan Wayne County", "Detroit", "MI", 42.21, -83.35, 1, 45),
    ("MSP", "Minneapolis-Saint Paul International", "Minneapolis", "MN", 44.88, -93.22, 1, 45),
    ("JFK", "John F. Kennedy International", "New York", "NY", 40.64, -73.78, 0, 55),
    ("LGA", "LaGuardia", "New York", "NY", 40.78, -73.87, 0, 50),
    ("BOS", "Boston Logan International", "Boston", "MA", 42.36, -71.01, 0, 45),
    ("ORD", "Chicago O'Hare International", "Chicago", "IL", 41.97, -87.91, 0, 50),
    ("DFW", "Dallas/Fort Worth International", "Dallas", "TX", 32.90, -97.04, 0, 45),
    ("LAX", "Los Angeles International", "Los Angeles", "CA", 33.94, -118.41, 0, 55),
    ("SEA", "Seattle-Tacoma International", "Seattle", "WA", 47.45, -122.31, 0, 45),
    ("MCO", "Orlando International", "Orlando", "FL", 28.43, -81.31, 0, 40),
    ("MIA", "Miami International", "Miami", "FL", 25.80, -80.29, 0, 45),
]
FLEET = [
    # type, seats, count, hourly cost
    ("A321", 191, 11, 7400.0),
    ("B737-900", 180, 10, 7100.0),
    ("A220-300", 130, 9, 5200.0),
]
OPS_DAY = date(2026, 12, 15)


def build_airline():
    rnd = random.Random(SEED)
    ap = {a[0]: a for a in AIRPORTS}
    hubs = [a[0] for a in AIRPORTS if a[6]]
    spokes = [a[0] for a in AIRPORTS if not a[6]]

    def block(o: str, d: str) -> int:
        dist = miles((ap[o][4], ap[o][5]), (ap[d][4], ap[d][5]))
        return int(round((35 + dist / 7.8) / 5) * 5)

    aircraft = []
    n = 0
    for ftype, seats, count, hcost in FLEET:
        for i in range(count):
            n += 1
            prefix = {"A321": "3", "B737-900": "8", "A220-300": "1"}[ftype]
            tail = f"N{prefix}{10 + i:02d}VP"
            base = hubs[(n - 1) % len(hubs)]
            year = rnd.randint(2012, 2024)
            aircraft.append(dict(tail_number=tail, aircraft_type=ftype, seat_capacity=seats, home_base=base,
                                 status="Active", year_built=year, hourly_operating_cost=hcost, planned_role="Line"))
    # two spares, no planned flying
    aircraft.append(dict(tail_number="N399VP", aircraft_type="A321", seat_capacity=191, home_base="ATL", status="Active",
                         year_built=2019, hourly_operating_cost=7400.0, planned_role="Spare"))
    aircraft.append(dict(tail_number="N199VP", aircraft_type="A220-300", seat_capacity=130, home_base="MSP", status="Active",
                         year_built=2021, hourly_operating_cost=5200.0, planned_role="Spare"))

    flights = []
    fid = 0
    fnum = 1200
    day0 = datetime(OPS_DAY.year, OPS_DAY.month, OPS_DAY.day)
    for ac in aircraft:
        if ac["planned_role"] == "Spare":
            continue
        station = ac["home_base"]
        t = day0 + timedelta(minutes=rnd.randrange(5 * 60 + 45, 8 * 60 + 30, 5))
        legs = 0
        last_spoke = None
        while True:
            if station in hubs:
                options = [s for s in spokes if s != last_spoke]
                if ac["aircraft_type"] == "A220-300":  # shorter-range flying
                    options = [s for s in options if block(station, s) <= 200] or options
                dest = rnd.choice(options)
                last_spoke = dest
            else:
                dest = ac["home_base"] if rnd.random() < 0.75 else rnd.choice([h for h in hubs])
            b = block(station, dest)
            arr = t + timedelta(minutes=b)
            if arr > day0 + timedelta(hours=23, minutes=30) or legs >= 6:
                break
            fid += 1
            fnum += rnd.randint(1, 7)
            load = rnd.uniform(0.72, 0.97)
            pax = int(ac["seat_capacity"] * load)
            dist = miles((ap[station][4], ap[station][5]), (ap[dest][4], ap[dest][5]))
            fare = round(90 + dist * rnd.uniform(0.12, 0.2), 2)
            flights.append(dict(flight_id=fid, flight_number=f"VP{fnum}", origin_code=station, destination_code=dest,
                                scheduled_departure=t, scheduled_arrival=arr, block_minutes=b,
                                assigned_tail=ac["tail_number"], booked_passengers=pax, average_fare=fare,
                                distance_miles=int(dist), flight_status="Scheduled"))
            legs += 1
            station = dest
            turn = ap[station][7] + rnd.choice([10, 15, 20, 25, 30, 40])
            t = arr + timedelta(minutes=turn)
            t = t.replace(minute=(t.minute // 5) * 5, second=0)
        # rotations should end at a hub so tomorrow starts clean; drop a trailing spoke leg pair if needed
    # disruptions
    a321_atl = next(a for a in aircraft if a["aircraft_type"] == "A321" and a["home_base"] == "ATL" and a["planned_role"] == "Line")
    b739 = next(a for a in aircraft if a["aircraft_type"] == "B737-900" and a["home_base"] == "MSP")
    disruptions = [
        dict(disruption_id=1, disruption_type="Aircraft AOG", airport_code=a321_atl["home_base"], tail_number=a321_atl["tail_number"],
             start_time=day0 + timedelta(hours=5), end_time=day0 + timedelta(hours=13), delay_minutes=None, severity="High",
             description=f"Hydraulic leak found on walkaround; {a321_atl['tail_number']} out of service until the actuator is replaced.",
             status="Active"),
        dict(disruption_id=2, disruption_type="Aircraft AOG", airport_code=b739["home_base"], tail_number=b739["tail_number"],
             start_time=day0, end_time=day0 + timedelta(hours=23, minutes=59), delay_minutes=None, severity="Critical",
             description=f"Bird strike damage inspection; {b739['tail_number']} grounded for the full day.", status="Active"),
        dict(disruption_id=3, disruption_type="Weather ground stop", airport_code="DTW", tail_number=None,
             start_time=day0 + timedelta(hours=10), end_time=day0 + timedelta(hours=12), delay_minutes=None, severity="High",
             description="Lake-effect snow squall: FAA ground stop for all DTW departures.", status="Active"),
        dict(disruption_id=4, disruption_type="ATC delay program", airport_code="LGA", tail_number=None,
             start_time=day0 + timedelta(hours=15), end_time=day0 + timedelta(hours=19), delay_minutes=45, severity="Medium",
             description="Ground delay program for low ceilings: departures held about 45 minutes.", status="Active"),
    ]
    policy = [dict(policy_id=1, policy_name="Standard recovery policy 2026", delay_cost_per_pax_minute=1.6,
                   cancellation_cost_per_pax=380.0, spill_cost_per_pax=240.0, aircraft_swap_cost=600.0,
                   out_of_position_cost=9000.0, max_delay_minutes=240, effective_from=date(2026, 1, 1))]
    airports = [dict(airport_code=a[0], airport_name=a[1], city=a[2], state=a[3], latitude=a[4], longitude=a[5],
                     is_hub=a[6], min_turn_minutes=a[7]) for a in AIRPORTS]
    return airports, aircraft, flights, disruptions, policy


def seed_airline():
    import pytds
    airports, aircraft, flights, disruptions, policy = build_airline()
    db = "airline_recovery"
    conn = pytds.connect(server=MS_HOST, port=MS_PORT, user="sa", password=ENV["MSSQL_SA_PASSWORD"],
                         database="master", autocommit=True, timeout=600)
    c = conn.cursor()
    c.execute(f"SELECT 1 FROM sys.databases WHERE name = '{db}'")
    if c.fetchone():
        c.execute(f"ALTER DATABASE [{db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE")
        c.execute(f"DROP DATABASE [{db}]")
    c.execute(f"CREATE DATABASE [{db}]")
    conn.close()
    conn = pytds.connect(server=MS_HOST, port=MS_PORT, user="sa", password=ENV["MSSQL_SA_PASSWORD"],
                         database=db, autocommit=True, timeout=600)
    c = conn.cursor()
    c.execute("""
        IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = 'appuser')
            CREATE USER [appuser] FOR LOGIN [appuser];
        ALTER ROLE db_owner ADD MEMBER [appuser];""")
    ddl = [
        """CREATE TABLE airport (
            airport_code CHAR(3) NOT NULL PRIMARY KEY,
            airport_name NVARCHAR(100) NOT NULL,
            city NVARCHAR(60) NOT NULL,
            state CHAR(2) NOT NULL,
            latitude DECIMAL(8,4) NOT NULL,
            longitude DECIMAL(8,4) NOT NULL,
            is_hub BIT NOT NULL,
            min_turn_minutes INT NOT NULL)""",
        """CREATE TABLE aircraft (
            tail_number VARCHAR(10) NOT NULL PRIMARY KEY,
            aircraft_type VARCHAR(20) NOT NULL,
            seat_capacity INT NOT NULL,
            home_base CHAR(3) NOT NULL REFERENCES airport(airport_code),
            status VARCHAR(20) NOT NULL,
            year_built INT NOT NULL,
            hourly_operating_cost DECIMAL(10,2) NOT NULL,
            planned_role VARCHAR(10) NOT NULL)""",
        """CREATE TABLE flight (
            flight_id INT NOT NULL PRIMARY KEY,
            flight_number VARCHAR(10) NOT NULL,
            origin_code CHAR(3) NOT NULL REFERENCES airport(airport_code),
            destination_code CHAR(3) NOT NULL REFERENCES airport(airport_code),
            scheduled_departure DATETIME2(0) NOT NULL,
            scheduled_arrival DATETIME2(0) NOT NULL,
            block_minutes INT NOT NULL,
            assigned_tail VARCHAR(10) NOT NULL REFERENCES aircraft(tail_number),
            booked_passengers INT NOT NULL,
            average_fare DECIMAL(10,2) NOT NULL,
            distance_miles INT NOT NULL,
            flight_status VARCHAR(20) NOT NULL)""",
        """CREATE TABLE disruption (
            disruption_id INT NOT NULL PRIMARY KEY,
            disruption_type VARCHAR(40) NOT NULL,
            airport_code CHAR(3) NULL REFERENCES airport(airport_code),
            tail_number VARCHAR(10) NULL REFERENCES aircraft(tail_number),
            start_time DATETIME2(0) NOT NULL,
            end_time DATETIME2(0) NOT NULL,
            delay_minutes INT NULL,
            severity VARCHAR(10) NOT NULL,
            description NVARCHAR(300) NOT NULL,
            status VARCHAR(10) NOT NULL)""",
        """CREATE TABLE recovery_cost_policy (
            policy_id INT NOT NULL PRIMARY KEY,
            policy_name NVARCHAR(80) NOT NULL,
            delay_cost_per_pax_minute DECIMAL(10,2) NOT NULL,
            cancellation_cost_per_pax DECIMAL(10,2) NOT NULL,
            spill_cost_per_pax DECIMAL(10,2) NOT NULL,
            aircraft_swap_cost DECIMAL(10,2) NOT NULL,
            out_of_position_cost DECIMAL(10,2) NOT NULL,
            max_delay_minutes INT NOT NULL,
            effective_from DATE NOT NULL)""",
    ]
    for d in ddl:
        c.execute(d)
    for table, rows in (("airport", airports), ("aircraft", aircraft), ("flight", flights),
                        ("disruption", disruptions), ("recovery_cost_policy", policy)):
        cols = list(rows[0].keys())
        sql = f"INSERT INTO {table} ({', '.join(cols)}) VALUES ({', '.join(['%s'] * len(cols))})"
        c.executemany(sql, [tuple(r[k] for k in cols) for r in rows])
        print(f"  mssql {db}.{table}: {len(rows)} rows")
    conn.close()


# ================================================================ AIRLINE CREW (SQL Server, same database)
CREW_TABLE_B = [(0, 239, [9, 9, 9, 9]), (240, 299, [10, 10, 10, 10]), (300, 359, [12, 12, 12, 12]), (360, 419, [13, 13, 12, 12]),
                (420, 719, [14, 14, 13, 13]), (720, 779, [13, 13, 13, 13]), (780, 1019, [12, 12, 12, 12]),
                (1020, 1319, [12, 12, 11, 11]), (1320, 1379, [11, 11, 10, 10]), (1380, 1439, [10, 10, 10, 9])]
CREW_TABLE_A = [(0, 299, 8), (300, 1199, 9), (1200, 1439, 8)]
NAMES_FIRST = ["Alex", "Jordan", "Taylor", "Morgan", "Casey", "Riley", "Avery", "Quinn", "Jamie", "Drew", "Reese", "Skyler",
               "Parker", "Rowan", "Emerson", "Hayden", "Sawyer", "Finley", "Dakota", "Kendall", "Logan", "Blake", "Cameron", "Elliot"]
NAMES_LAST = ["Nguyen", "Patel", "Garcia", "Kim", "Okafor", "Silva", "Novak", "Haddad", "Larsen", "Moreau", "Tanaka", "Mensah",
              "Rossi", "Kowalski", "Brennan", "Ibrahim", "Sato", "Dubois", "Alvarez", "Fischer", "Reyes", "Chen", "Walsh", "Osei"]


def build_crew(flights, aircraft):
    """Pilots for the operating day: every planned flight has a captain (CA) and first officer (FO) whose duties follow
    the aircraft rotations, plus reserves at the hubs, 28 days of duty history, and today's sick calls. A few people are
    set up close to FAA Part 117 limits so the rules change the recovery plan."""
    rnd = random.Random(SEED + 117)
    day0 = datetime(OPS_DAY.year, OPS_DAY.month, OPS_DAY.day)
    report_min = 60
    ac_type = {a["tail_number"]: a["aircraft_type"] for a in aircraft}
    ac_base = {a["tail_number"]: a["home_base"] for a in aircraft}
    hubs = [a[0] for a in AIRPORTS if a[6]]

    def limit_b(report, legs):
        m = report.hour * 60 + report.minute
        return next(l for a, b, l in CREW_TABLE_B if a <= m <= b)[min(legs, 4) - 1]

    def limit_a(report):
        m = report.hour * 60 + report.minute
        return next(l for a, b, l in CREW_TABLE_A if a <= m <= b)

    # planned duties: split each tail's day into legal duties of up to 4 legs
    duties = []
    by_tail = {}
    for f in sorted(flights, key=lambda f: f["scheduled_departure"]):
        by_tail.setdefault(f["assigned_tail"], []).append(f)
    for tail, legs in sorted(by_tail.items()):
        cur = []
        for f in legs:
            trial = cur + [f]
            report = trial[0]["scheduled_departure"] - timedelta(minutes=report_min)
            span = (trial[-1]["scheduled_arrival"] - report).total_seconds() / 3600
            work = sum(x["block_minutes"] for x in trial) / 60
            if cur and (len(trial) > 4 or span > limit_b(report, len(trial)) or work > limit_a(report)):
                duties.append((tail, cur))
                cur = [f]
            else:
                cur = trial
        if cur:
            duties.append((tail, cur))

    crew, quals, assignments, history, unavailable = [], [], [], [], []
    seq = 1000

    def person(position, ftype, station, status):
        nonlocal seq
        seq += 1
        cid = f"C{seq}"
        base = station if station in hubs else hubs[seq % len(hubs)]
        crew.append(dict(crew_id=cid, full_name=f"{rnd.choice(NAMES_FIRST)} {rnd.choice(NAMES_LAST)}", position=position,
                         base_airport=base, start_station=station, crew_status=status,
                         hourly_pay=round((310 if position == "CA" else 185) * rnd.uniform(0.85, 1.15), 2),
                         seniority_years=rnd.randint(2, 28) if position == "CA" else rnd.randint(0, 12)))
        quals.append(dict(crew_id=cid, aircraft_type=ftype, position=position,
                          qualified_until=date(2027, rnd.randint(1, 12), rnd.randint(1, 28))))
        return cid

    def past_duties(cid, first_report, intensity=1.0, last_release=None, no_long_break=False):
        """28 days of history ending before today's first report: 4-on/3-off style lines, ~65-85 flight hours."""
        t = day0 - timedelta(days=28)
        phase = rnd.randrange(7)  # 4 days on, 3 days off, staggered per pilot
        rows = []
        while t < day0:
            k = ((t - (day0 - timedelta(days=28))).days + phase) % 7
            if no_long_break or k < 4:
                day = t.date()
                rep = datetime(day.year, day.month, day.day) + timedelta(minutes=rnd.randrange(5 * 60, 11 * 60, 5))
                span = rnd.uniform(7.0, 10.0)
                rel = rep + timedelta(hours=span)
                fly = min(span - 2.0, rnd.uniform(3.5, 5.2) * intensity)
                if rel > first_report - timedelta(hours=11):  # keep today legal unless a trap says otherwise
                    break
                rows.append(dict(crew_id=cid, report_time=rep, release_time=rel, flight_minutes=int(fly * 60), duty_type="FDP"))
            t += timedelta(days=1)
        if last_release is not None:
            rows = [r for r in rows if r["release_time"] < last_release - timedelta(hours=12)]
            rows.append(dict(crew_id=cid, report_time=last_release - timedelta(hours=9, minutes=30), release_time=last_release,
                             flight_minutes=380, duty_type="FDP"))
        history.extend(rows)

    line_duties = []
    for tail, legs in duties:
        ftype = ac_type[tail]
        report = legs[0]["scheduled_departure"] - timedelta(minutes=report_min)
        for pos in ("CA", "FO"):
            cid = person(pos, ftype, legs[0]["origin_code"], "Line")
            past_duties(cid, report)
            line_duties.append((cid, pos, legs, report))
            for f in legs:
                assignments.append(dict(flight_id=f["flight_id"], crew_id=cid, crew_position=pos, assignment_status="Planned"))

    # reserves: one CA and one FO per fleet type at each hub, on airport standby from 04:30
    # a thin bench (about half the hub/fleet/seat combinations), so covering open seats takes real trade-offs
    reserves = []
    for hub in hubs:
        for ftype, _, _, _ in FLEET:
            for pos in ("CA", "FO"):
                if rnd.random() < 0.15:
                    continue
                cid = person(pos, ftype, hub, "Reserve")
                reserves.append((cid, hub, ftype, pos))
                past_duties(cid, day0 + timedelta(hours=5), intensity=0.9)

    # --- the day's problems
    morning = sorted([d for d in line_duties if d[3].hour < 9], key=lambda d: (d[3], d[0]))
    sick = morning[0:24:3][:8]
    reasons = ["Sick call", "Sick call", "Fatigue call", "Family emergency", "Sick call", "Timed out yesterday", "Sick call", "Fatigue call"]
    for (cid, pos, legs, report), why in zip(sick, reasons):
        unavailable.append(dict(crew_id=cid, unavailable_from=day0, unavailable_to=day0 + timedelta(hours=23, minutes=59),
                                reason=why))
    # a line pilot released late last night: today's planned duty breaks the 10-hour rest rule
    late = next(d for d in line_duties if d[3].hour < 8 and d not in sick)
    history[:] = [h for h in history if h["crew_id"] != late[0]]
    past_duties(late[0], late[3] + timedelta(hours=12), last_release=late[3] - timedelta(hours=8, minutes=15))
    # traps on reserves at the hub of the first sick call
    hub0 = sick[0][2][0]["origin_code"] if sick[0][2][0]["origin_code"] in hubs else hubs[0]
    type0 = ac_type[sick[0][2][0]["assigned_tail"]]
    near_100 = next((r for r in reserves if r[1] == hub0 and r[2] == type0 and r[3] == sick[0][1]), None)
    if near_100 is None:
        cid = person(sick[0][1], type0, hub0, "Reserve")
        near_100 = (cid, hub0, type0, sick[0][1])
        reserves.append(near_100)
    history[:] = [h for h in history if h["crew_id"] != near_100[0]]
    t = day0 - timedelta(days=27)
    while t < day0 - timedelta(days=1):  # a heavy month: ~97 flight hours in the last 672
        rep = t + timedelta(hours=6)
        history.append(dict(crew_id=near_100[0], report_time=rep, release_time=rep + timedelta(hours=10),
                            flight_minutes=int(6.95 * 60), duty_type="FDP"))
        t += timedelta(days=2)
    other = [r for r in reserves if r[1] != hub0]
    late_res = other[1]  # released at 23:10 last night: can't report before 09:10
    history[:] = [h for h in history if h["crew_id"] != late_res[0]]
    past_duties(late_res[0], day0 + timedelta(hours=20), last_release=day0 - timedelta(minutes=50))
    no_break = other[4]  # worked every day this week: no 30-hour break in the last 168 hours
    history[:] = [h for h in history if h["crew_id"] != no_break[0]]
    for k in range(7, 0, -1):
        rep = day0 - timedelta(days=k) + timedelta(hours=8)
        history.append(dict(crew_id=no_break[0], report_time=rep, release_time=rep + timedelta(hours=8),
                            flight_minutes=300, duty_type="FDP"))
    for i, h in enumerate(sorted(history, key=lambda h: (h["crew_id"], h["report_time"])), 1):
        h["duty_id"] = i
    history.sort(key=lambda h: h["duty_id"])
    history = [dict(duty_id=h["duty_id"], crew_id=h["crew_id"], report_time=h["report_time"], release_time=h["release_time"],
                    flight_minutes=h["flight_minutes"], duty_type=h["duty_type"]) for h in history]
    for i, a in enumerate(assignments, 1):
        a["assignment_id"] = i
    assignments = [dict(assignment_id=a["assignment_id"], flight_id=a["flight_id"], crew_id=a["crew_id"],
                        crew_position=a["crew_position"], assignment_status=a["assignment_status"]) for a in assignments]
    for i, u in enumerate(unavailable, 1):
        u["unavailability_id"] = i
    unavailable = [dict(unavailability_id=u["unavailability_id"], crew_id=u["crew_id"], unavailable_from=u["unavailable_from"],
                        unavailable_to=u["unavailable_to"], reason=u["reason"]) for u in unavailable]
    for i, q in enumerate(quals, 1):
        q["qualification_id"] = i
    quals = [dict(qualification_id=q["qualification_id"], crew_id=q["crew_id"], aircraft_type=q["aircraft_type"],
                  position=q["position"], qualified_until=q["qualified_until"]) for q in quals]
    policy = [dict(policy_id=1, policy_name="Crew recovery policy 2026", report_minutes_before=60, min_connection_minutes=30,
                   max_connection_minutes=240, reserve_callout_cost=450.0, reassignment_cost=250.0,
                   cancellation_cost_per_pax=380.0, effective_from=date(2026, 1, 1))]
    return crew, quals, assignments, history, unavailable, policy


def seed_crew():
    """Adds (or replaces) the crew tables in airline_recovery without touching the flight tables."""
    import pytds
    airports, aircraft, flights, disruptions, policy = build_airline()
    crew, quals, assignments, history, unavailable, cpolicy = build_crew(flights, aircraft)
    conn = pytds.connect(server=MS_HOST, port=MS_PORT, user="sa", password=ENV["MSSQL_SA_PASSWORD"],
                         database="airline_recovery", autocommit=True, timeout=600)
    c = conn.cursor()
    for t in ("crew_unavailability", "crew_duty_history", "crew_assignment", "crew_qualification", "crew_member", "crew_recovery_policy"):
        c.execute(f"IF OBJECT_ID('{t}', 'U') IS NOT NULL DROP TABLE {t}")
    for d in [
        """CREATE TABLE crew_member (
            crew_id VARCHAR(10) NOT NULL PRIMARY KEY,
            full_name NVARCHAR(80) NOT NULL,
            position CHAR(2) NOT NULL,
            base_airport CHAR(3) NOT NULL REFERENCES airport(airport_code),
            start_station CHAR(3) NOT NULL REFERENCES airport(airport_code),
            crew_status VARCHAR(10) NOT NULL,
            hourly_pay DECIMAL(10,2) NOT NULL,
            seniority_years INT NOT NULL)""",
        """CREATE TABLE crew_qualification (
            qualification_id INT NOT NULL PRIMARY KEY,
            crew_id VARCHAR(10) NOT NULL REFERENCES crew_member(crew_id),
            aircraft_type VARCHAR(20) NOT NULL,
            position CHAR(2) NOT NULL,
            qualified_until DATE NOT NULL)""",
        """CREATE TABLE crew_assignment (
            assignment_id INT NOT NULL PRIMARY KEY,
            flight_id INT NOT NULL REFERENCES flight(flight_id),
            crew_id VARCHAR(10) NOT NULL REFERENCES crew_member(crew_id),
            crew_position CHAR(2) NOT NULL,
            assignment_status VARCHAR(12) NOT NULL)""",
        """CREATE TABLE crew_duty_history (
            duty_id INT NOT NULL PRIMARY KEY,
            crew_id VARCHAR(10) NOT NULL REFERENCES crew_member(crew_id),
            report_time DATETIME2(0) NOT NULL,
            release_time DATETIME2(0) NOT NULL,
            flight_minutes INT NOT NULL,
            duty_type VARCHAR(10) NOT NULL)""",
        """CREATE TABLE crew_unavailability (
            unavailability_id INT NOT NULL PRIMARY KEY,
            crew_id VARCHAR(10) NOT NULL REFERENCES crew_member(crew_id),
            unavailable_from DATETIME2(0) NOT NULL,
            unavailable_to DATETIME2(0) NOT NULL,
            reason NVARCHAR(80) NOT NULL)""",
        """CREATE TABLE crew_recovery_policy (
            policy_id INT NOT NULL PRIMARY KEY,
            policy_name NVARCHAR(80) NOT NULL,
            report_minutes_before INT NOT NULL,
            min_connection_minutes INT NOT NULL,
            max_connection_minutes INT NOT NULL,
            reserve_callout_cost DECIMAL(10,2) NOT NULL,
            reassignment_cost DECIMAL(10,2) NOT NULL,
            cancellation_cost_per_pax DECIMAL(10,2) NOT NULL,
            effective_from DATE NOT NULL)""",
    ]:
        c.execute(d)
    for table, rows in (("crew_member", crew), ("crew_qualification", quals), ("crew_assignment", assignments),
                        ("crew_duty_history", history), ("crew_unavailability", unavailable), ("crew_recovery_policy", cpolicy)):
        cols = list(rows[0].keys())
        c.executemany(f"INSERT INTO {table} ({', '.join(cols)}) VALUES ({', '.join(['%s'] * len(cols))})",
                      [tuple(r[k] for k in cols) for r in rows])
        print(f"  mssql airline_recovery.{table}: {len(rows)} rows")
    conn.close()


# ================================================================ SUPPLY CHAIN (Oracle)
PRODUCTS = [
    ("P100", "Cordless Drill 18V", "Power Tools", 1.9, 129.0),
    ("P110", "Impact Driver 18V", "Power Tools", 1.6, 149.0),
    ("P120", "Circular Saw 7-1/4in", "Power Tools", 4.1, 179.0),
    ("P200", "Battery Pack 5Ah", "Batteries", 0.7, 99.0),
    ("P210", "Dual-Port Charger", "Batteries", 0.9, 69.0),
    ("P300", "LED Work Light", "Accessories", 1.2, 59.0),
]
PLANTS = [
    ("PL-MTY", "Monterrey Assembly", "Monterrey", "MX", 25.67, -100.31),
    ("PL-GVL", "Greenville Plant", "Greenville", "US", 34.85, -82.40),
    ("PL-CMH", "Columbus Plant", "Columbus", "US", 39.96, -82.99),
    ("PL-RNO", "Reno Plant", "Reno", "US", 39.53, -119.81),
    ("PL-GPH", "Guelph Plant", "Guelph", "CA", 43.54, -80.25),
]
DCS = [
    ("DC-ATL", "Atlanta DC", "Atlanta", 33.75, -84.39),
    ("DC-DFW", "Dallas DC", "Dallas", 32.78, -96.80),
    ("DC-ORD", "Chicago DC", "Chicago", 41.88, -87.63),
    ("DC-LAX", "Los Angeles DC", "Los Angeles", 34.05, -118.24),
    ("DC-EWR", "Newark DC", "Newark", 40.74, -74.17),
    ("DC-SEA", "Seattle DC", "Seattle", 47.61, -122.33),
]
MARKETS = [
    ("M-NYC", "New York Metro", "Northeast", 40.71, -74.01, 1.6),
    ("M-BOS", "Boston", "Northeast", 42.36, -71.06, 0.7),
    ("M-PHL", "Philadelphia", "Northeast", 39.95, -75.17, 0.7),
    ("M-ATL", "Atlanta", "Southeast", 33.75, -84.39, 0.8),
    ("M-MIA", "Miami", "Southeast", 25.76, -80.19, 0.8),
    ("M-CLT", "Charlotte", "Southeast", 35.23, -80.84, 0.5),
    ("M-CHI", "Chicago", "Midwest", 41.88, -87.63, 1.1),
    ("M-DET", "Detroit", "Midwest", 42.33, -83.05, 0.6),
    ("M-MSP", "Minneapolis", "Midwest", 44.98, -93.27, 0.5),
    ("M-DAL", "Dallas-Fort Worth", "South", 32.78, -96.80, 1.0),
    ("M-HOU", "Houston", "South", 29.76, -95.37, 0.9),
    ("M-PHX", "Phoenix", "West", 33.45, -112.07, 0.6),
    ("M-LAX", "Los Angeles", "West", 34.05, -118.24, 1.4),
    ("M-SFO", "San Francisco Bay", "West", 37.77, -122.42, 0.8),
    ("M-SEA", "Seattle", "West", 47.61, -122.33, 0.6),
    ("M-DEN", "Denver", "Mountain", 39.74, -104.99, 0.6),
]
WEEKS = [date(2026, 11, 30), date(2026, 12, 7), date(2026, 12, 14), date(2026, 12, 21)]


def build_supply():
    rnd = random.Random(SEED + 1)
    base_week = {"P100": 2600, "P110": 1900, "P120": 900, "P200": 3400, "P210": 1500, "P300": 1100}
    season = [1.0, 1.12, 1.28, 0.95]
    products = [dict(product_id=p[0], product_name=p[1], category=p[2], unit_weight_kg=p[3], list_price=p[4]) for p in PRODUCTS]
    plants = [dict(plant_id=p[0], plant_name=p[1], city=p[2], country=p[3], latitude=p[4], longitude=p[5], status="Operating")
              for p in PLANTS]
    dcs = [dict(dc_id=d[0], dc_name=d[1], city=d[2], latitude=d[3], longitude=d[4],
                weekly_throughput_units=rnd.choice([9000, 10000, 11000, 12000]),
                handling_cost_per_unit=round(rnd.uniform(0.6, 1.1), 2)) for d in DCS]
    markets = [dict(market_id=m[0], market_name=m[1], region=m[2], latitude=m[3], longitude=m[4]) for m in MARKETS]
    weight = {m[0]: m[5] for m in MARKETS}
    total_w = sum(weight.values())

    plant_products = []
    makes = {  # which plant makes which products
        "PL-MTY": ["P100", "P110", "P120", "P300"],
        "PL-GVL": ["P100", "P110", "P200", "P210"],
        "PL-CMH": ["P120", "P200", "P210", "P300"],
        "PL-RNO": ["P100", "P200", "P210"],
        "PL-GPH": ["P110", "P120", "P300"],
    }
    makers = {p: [pl for pl, ps in makes.items() if p in ps] for p in base_week}
    for pl, ps in makes.items():
        for p in ps:
            share = base_week[p] * 1.35 / len(makers[p])  # ~35% slack network-wide at base demand
            cost_factor = {"PL-MTY": 0.82, "PL-GVL": 1.0, "PL-CMH": 1.04, "PL-RNO": 1.08, "PL-GPH": 1.12}[pl]
            price = next(x[4] for x in PRODUCTS if x[0] == p)
            plant_products.append(dict(plant_id=pl, product_id=p, unit_production_cost=round(price * 0.38 * cost_factor * rnd.uniform(0.95, 1.05), 2),
                                       max_weekly_units=int(round(share * rnd.uniform(0.9, 1.15), -1))))
    plant_dc = []
    lid = 0
    for pl in PLANTS:
        for d in DCS:
            dist = miles((pl[4], pl[5]), (d[3], d[4]))
            if dist > 2300:
                continue
            lid += 1
            cross = 1.18 if pl[3] != "US" else 1.0
            plant_dc.append(dict(lane_id=lid, plant_id=pl[0], dc_id=d[0], freight_cost_per_unit=round((0.9 + dist * 0.0021) * cross, 2),
                                 transit_days=max(1, int(dist / 500) + (1 if pl[3] != "US" else 0)),
                                 max_weekly_units=rnd.choice([4000, 5000, 6000, 8000])))
    dc_market = []
    lid = 0
    for d in DCS:
        for mk in MARKETS:
            dist = miles((d[3], d[4]), (mk[3], mk[4]))
            if dist > 1500:
                continue
            lid += 1
            dc_market.append(dict(lane_id=lid, dc_id=d[0], market_id=mk[0], delivery_cost_per_unit=round(0.7 + dist * 0.0032, 2),
                                  transit_days=max(1, int(dist / 450))))
    # markets with no DC within 1500mi get the nearest one
    served = {r["market_id"] for r in dc_market}
    for mk in MARKETS:
        if mk[0] in served:
            continue
        d = min(DCS, key=lambda x: miles((x[3], x[4]), (mk[3], mk[4])))
        dist = miles((d[3], d[4]), (mk[3], mk[4]))
        lid += 1
        dc_market.append(dict(lane_id=lid, dc_id=d[0], market_id=mk[0], delivery_cost_per_unit=round(0.7 + dist * 0.0032, 2),
                              transit_days=max(1, int(dist / 450))))
    demand = []
    fid = 0
    for wi, wk in enumerate(WEEKS):
        for mk in MARKETS:
            for p in PRODUCTS:
                fid += 1
                units = int(base_week[p[0]] * season[wi] * weight[mk[0]] / total_w * rnd.uniform(0.85, 1.15))
                demand.append(dict(forecast_id=fid, market_id=mk[0], product_id=p[0], week_start=wk, forecast_units=units,
                                   unmet_penalty_per_unit=round(p[4] * 0.55, 2), forecast_confidence=round(rnd.uniform(0.7, 0.95), 2)))
    disruptions = [
        dict(disruption_id=1, disruption_type="Plant fire", plant_id="PL-GVL", dc_id=None, capacity_loss_pct=70.0,
             week_start=date(2026, 12, 7), week_end=date(2026, 12, 20), status="Active",
             description="Electrical fire in the Greenville battery line; two of three lines down for two weeks."),
        dict(disruption_id=2, disruption_type="DC flooding", plant_id=None, dc_id="DC-DFW", capacity_loss_pct=40.0,
             week_start=date(2026, 12, 14), week_end=date(2026, 12, 20), status="Active",
             description="Roof leak flooded two Dallas DC dock doors; inbound and outbound throughput reduced."),
    ]
    return products, plants, plant_products, dcs, markets, plant_dc, dc_market, demand, disruptions


def seed_supply():
    import oracledb
    (products, plants, plant_products, dcs, markets, plant_dc, dc_market, demand, disruptions) = build_supply()
    schema = "SUPPLY_CHAIN"
    sysc = oracledb.connect(user="SYSTEM", password=ENV["ORACLE_PASSWORD"], dsn=f"{ORA_HOST}:{ORA_PORT}/FREEPDB1")
    cur = sysc.cursor()
    cur.execute("SELECT 1 FROM all_users WHERE username = :u", {"u": schema})
    if cur.fetchone():
        cur.execute(f"DROP USER {schema} CASCADE")
    pw = ENV["APP_USER_PASSWORD"].replace('"', '""')
    cur.execute(f'CREATE USER {schema} IDENTIFIED BY "{pw}" QUOTA UNLIMITED ON USERS')
    cur.execute(f"GRANT CONNECT, RESOURCE, CREATE VIEW, UNLIMITED TABLESPACE TO {schema}")
    sysc.commit()
    sysc.close()
    conn = oracledb.connect(user=schema, password=ENV["APP_USER_PASSWORD"], dsn=f"{ORA_HOST}:{ORA_PORT}/FREEPDB1")
    cur = conn.cursor()
    ddl = [
        """CREATE TABLE product (
            product_id VARCHAR2(10) PRIMARY KEY, product_name VARCHAR2(80) NOT NULL, category VARCHAR2(40) NOT NULL,
            unit_weight_kg NUMBER(6,2) NOT NULL, list_price NUMBER(10,2) NOT NULL)""",
        """CREATE TABLE plant (
            plant_id VARCHAR2(10) PRIMARY KEY, plant_name VARCHAR2(80) NOT NULL, city VARCHAR2(60) NOT NULL,
            country CHAR(2) NOT NULL, latitude NUMBER(8,4), longitude NUMBER(8,4), status VARCHAR2(20) NOT NULL)""",
        """CREATE TABLE plant_product (
            plant_id VARCHAR2(10) NOT NULL REFERENCES plant(plant_id),
            product_id VARCHAR2(10) NOT NULL REFERENCES product(product_id),
            unit_production_cost NUMBER(10,2) NOT NULL, max_weekly_units NUMBER(10) NOT NULL,
            CONSTRAINT pk_plant_product PRIMARY KEY (plant_id, product_id))""",
        """CREATE TABLE distribution_center (
            dc_id VARCHAR2(10) PRIMARY KEY, dc_name VARCHAR2(80) NOT NULL, city VARCHAR2(60) NOT NULL,
            latitude NUMBER(8,4), longitude NUMBER(8,4), weekly_throughput_units NUMBER(10) NOT NULL,
            handling_cost_per_unit NUMBER(8,2) NOT NULL)""",
        """CREATE TABLE market (
            market_id VARCHAR2(10) PRIMARY KEY, market_name VARCHAR2(80) NOT NULL, region VARCHAR2(30) NOT NULL,
            latitude NUMBER(8,4), longitude NUMBER(8,4))""",
        """CREATE TABLE plant_dc_lane (
            lane_id NUMBER(10) PRIMARY KEY, plant_id VARCHAR2(10) NOT NULL REFERENCES plant(plant_id),
            dc_id VARCHAR2(10) NOT NULL REFERENCES distribution_center(dc_id),
            freight_cost_per_unit NUMBER(8,2) NOT NULL, transit_days NUMBER(3) NOT NULL, max_weekly_units NUMBER(10) NOT NULL)""",
        """CREATE TABLE dc_market_lane (
            lane_id NUMBER(10) PRIMARY KEY, dc_id VARCHAR2(10) NOT NULL REFERENCES distribution_center(dc_id),
            market_id VARCHAR2(10) NOT NULL REFERENCES market(market_id),
            delivery_cost_per_unit NUMBER(8,2) NOT NULL, transit_days NUMBER(3) NOT NULL)""",
        """CREATE TABLE demand_forecast (
            forecast_id NUMBER(10) PRIMARY KEY, market_id VARCHAR2(10) NOT NULL REFERENCES market(market_id),
            product_id VARCHAR2(10) NOT NULL REFERENCES product(product_id), week_start DATE NOT NULL,
            forecast_units NUMBER(10) NOT NULL, unmet_penalty_per_unit NUMBER(10,2) NOT NULL, forecast_confidence NUMBER(4,2))""",
        """CREATE TABLE supply_disruption (
            disruption_id NUMBER(10) PRIMARY KEY, disruption_type VARCHAR2(40) NOT NULL,
            plant_id VARCHAR2(10) REFERENCES plant(plant_id), dc_id VARCHAR2(10) REFERENCES distribution_center(dc_id),
            capacity_loss_pct NUMBER(5,1) NOT NULL, week_start DATE NOT NULL, week_end DATE NOT NULL,
            status VARCHAR2(10) NOT NULL, description VARCHAR2(300) NOT NULL)""",
    ]
    for d in ddl:
        cur.execute(d)
    for table, rows in (("product", products), ("plant", plants), ("plant_product", plant_products),
                        ("distribution_center", dcs), ("market", markets), ("plant_dc_lane", plant_dc),
                        ("dc_market_lane", dc_market), ("demand_forecast", demand), ("supply_disruption", disruptions)):
        cols = list(rows[0].keys())
        sql = f"INSERT INTO {table} ({', '.join(cols)}) VALUES ({', '.join(':' + str(i + 1) for i in range(len(cols)))})"
        cur.executemany(sql, [tuple(r[k] for k in cols) for r in rows])
        print(f"  oracle {schema}.{table}: {len(rows)} rows")
    conn.commit()
    conn.close()


# ================================================================ RETAIL WORKFORCE (MySQL)
STORES = [
    ("S01", "Harbor Outfitters Downtown Seattle", "Seattle", "WA", 9, 21, 1.25),
    ("S02", "Harbor Outfitters Bellevue Square", "Bellevue", "WA", 9, 21, 1.0),
    ("S03", "Harbor Outfitters Tacoma Mall", "Tacoma", "WA", 9, 21, 0.85),
]
ROLES = [("CASHIER", "Cashier", 1), ("SALES", "Sales Associate", 1), ("SUPERVISOR", "Shift Supervisor", 1)]
SHIFTS = [
    ("OPEN", "Opening", 8, 16, 7.5),
    ("MID", "Mid-day", 11, 19, 7.5),
    ("CLOSE", "Closing", 13, 21, 7.5),
    ("AM4", "Short morning", 9, 13, 4.0),
    ("PM4", "Short evening", 17, 21, 4.0),
]
FIRST = ["Ava", "Liam", "Maya", "Noah", "Zoe", "Ethan", "Leah", "Owen", "Nora", "Caleb", "Ivy", "Mateo", "Ruby", "Eli", "Aria",
         "Jonah", "Sofia", "Luca", "Hana", "Isaac", "Mila", "Theo", "Priya", "Diego", "Amara", "Kai", "Lena", "Omar", "Tess", "Ravi"]
LAST = ["Nguyen", "Garcia", "Patel", "Kim", "Johnson", "Martinez", "Chen", "Okafor", "Silva", "Larsen", "Haddad", "Murphy",
        "Tanaka", "Rossi", "Novak", "Ali", "Brooks", "Ortiz", "Singh", "Walsh"]
WEEK_START = date(2026, 12, 14)  # holiday week


def build_retail():
    rnd = random.Random(SEED + 2)
    stores = [dict(store_id=s[0], store_name=s[1], city=s[2], state=s[3], open_hour=s[4], close_hour=s[5]) for s in STORES]
    roles = [dict(role_code=r[0], role_name=r[1], min_staff_on_floor=r[2]) for r in ROLES]
    shifts = [dict(shift_code=s[0], shift_name=s[1], start_hour=s[2], end_hour=s[3], paid_hours=s[4]) for s in SHIFTS]
    employees = []
    eid = 1000
    used = set()
    for s in STORES:
        for role, count, wage in (("CASHIER", 10, (17.5, 20.5)), ("SALES", 9, (18.5, 22.5)), ("SUPERVISOR", 3, (26.0, 31.0))):
            for i in range(count):
                eid += 1
                while True:
                    name = f"{rnd.choice(FIRST)} {rnd.choice(LAST)}"
                    if name not in used:
                        used.add(name)
                        break
                ft = role == "SUPERVISOR" or rnd.random() < 0.45
                employees.append(dict(employee_id=eid, store_id=s[0], full_name=name, role_code=role,
                                      employment_type="Full-time" if ft else "Part-time",
                                      hourly_wage=round(rnd.uniform(*wage), 2),
                                      max_hours_per_week=40 if ft else rnd.choice([24, 28, 32]),
                                      min_hours_per_week=32 if ft else 12,
                                      hire_date=date(2026, 1, 1) - timedelta(days=rnd.randint(30, 2400))))
    demand = []
    did = 0
    for s in STORES:
        for d in range(7):
            day = WEEK_START + timedelta(days=d)
            weekend = day.weekday() >= 5
            holiday_boost = 1.0 + 0.08 * d  # builds toward the weekend before Christmas
            for h in range(s[4], s[5]):
                curve = {9: 0.5, 10: 0.65, 11: 0.85, 12: 1.0, 13: 1.0, 14: 0.85, 15: 0.8, 16: 0.9, 17: 1.05, 18: 1.0, 19: 0.8, 20: 0.55}[h]
                traffic = curve * s[6] * holiday_boost * (1.3 if weekend else 1.0)
                for role, scale in (("CASHIER", 3.6), ("SALES", 3.0)):
                    did += 1
                    demand.append(dict(demand_id=did, store_id=s[0], role_code=role, demand_date=day, hour_of_day=h,
                                       required_staff=max(1, int(round(traffic * scale * rnd.uniform(0.9, 1.1))))))
                did += 1
                demand.append(dict(demand_id=did, store_id=s[0], role_code="SUPERVISOR", demand_date=day, hour_of_day=h,
                                   required_staff=1))
    time_off = []
    rid = 0
    for e in rnd.sample(employees, 14):
        rid += 1
        time_off.append(dict(request_id=rid, employee_id=e["employee_id"], request_date=WEEK_START + timedelta(days=rnd.randint(0, 6)),
                             reason=rnd.choice(["Vacation", "Sick", "Family", "Appointment"]), status="Approved"))
    policy = [dict(policy_id=1, policy_name="Holiday 2026 staffing policy", understaff_penalty_per_hour=48.0,
                   min_rest_hours=11, max_days_per_week=5, min_hours_shortfall_penalty=12.0, effective_from=date(2026, 11, 1))]
    return stores, roles, shifts, employees, demand, time_off, policy


def seed_retail():
    import pymysql
    stores, roles, shifts, employees, demand, time_off, policy = build_retail()
    db = "retail_workforce"
    root = pymysql.connect(host=MY_HOST, port=MY_PORT, user="root", password=ENV["MYSQL_ROOT_PASSWORD"], autocommit=True)
    c = root.cursor()
    c.execute(f"DROP DATABASE IF EXISTS `{db}`")
    c.execute(f"CREATE DATABASE `{db}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci")
    c.execute(f"GRANT ALL PRIVILEGES ON `{db}`.* TO `{ENV['MYSQL_USER']}`@'%'")
    c.execute("FLUSH PRIVILEGES")
    root.close()
    conn = pymysql.connect(host=MY_HOST, port=MY_PORT, user="root", password=ENV["MYSQL_ROOT_PASSWORD"], database=db, autocommit=True)
    c = conn.cursor()
    ddl = [
        """CREATE TABLE store (store_id VARCHAR(5) PRIMARY KEY, store_name VARCHAR(80) NOT NULL, city VARCHAR(40) NOT NULL,
            state CHAR(2) NOT NULL, open_hour INT NOT NULL, close_hour INT NOT NULL)""",
        """CREATE TABLE staff_role (role_code VARCHAR(12) PRIMARY KEY, role_name VARCHAR(40) NOT NULL, min_staff_on_floor INT NOT NULL)""",
        """CREATE TABLE shift_template (shift_code VARCHAR(8) PRIMARY KEY, shift_name VARCHAR(40) NOT NULL, start_hour INT NOT NULL,
            end_hour INT NOT NULL, paid_hours DECIMAL(4,1) NOT NULL)""",
        """CREATE TABLE employee (employee_id INT PRIMARY KEY, store_id VARCHAR(5) NOT NULL, full_name VARCHAR(80) NOT NULL,
            role_code VARCHAR(12) NOT NULL, employment_type VARCHAR(12) NOT NULL, hourly_wage DECIMAL(6,2) NOT NULL,
            max_hours_per_week INT NOT NULL, min_hours_per_week INT NOT NULL, hire_date DATE NOT NULL,
            FOREIGN KEY (store_id) REFERENCES store(store_id), FOREIGN KEY (role_code) REFERENCES staff_role(role_code))""",
        """CREATE TABLE staffing_demand (demand_id INT PRIMARY KEY, store_id VARCHAR(5) NOT NULL, role_code VARCHAR(12) NOT NULL,
            demand_date DATE NOT NULL, hour_of_day INT NOT NULL, required_staff INT NOT NULL,
            FOREIGN KEY (store_id) REFERENCES store(store_id), FOREIGN KEY (role_code) REFERENCES staff_role(role_code))""",
        """CREATE TABLE time_off_request (request_id INT PRIMARY KEY, employee_id INT NOT NULL, request_date DATE NOT NULL,
            reason VARCHAR(20) NOT NULL, status VARCHAR(10) NOT NULL, FOREIGN KEY (employee_id) REFERENCES employee(employee_id))""",
        """CREATE TABLE labor_policy (policy_id INT PRIMARY KEY, policy_name VARCHAR(80) NOT NULL,
            understaff_penalty_per_hour DECIMAL(8,2) NOT NULL, min_rest_hours INT NOT NULL, max_days_per_week INT NOT NULL,
            min_hours_shortfall_penalty DECIMAL(8,2) NOT NULL, effective_from DATE NOT NULL)""",
    ]
    for d in ddl:
        c.execute(d)
    for table, rows in (("store", stores), ("staff_role", roles), ("shift_template", shifts), ("employee", employees),
                        ("staffing_demand", demand), ("time_off_request", time_off), ("labor_policy", policy)):
        cols = list(rows[0].keys())
        sql = f"INSERT INTO {table} ({', '.join(cols)}) VALUES ({', '.join(['%s'] * len(cols))})"
        c.executemany(sql, [tuple(r[k] for k in cols) for r in rows])
        print(f"  mysql {db}.{table}: {len(rows)} rows")
    conn.close()


if __name__ == "__main__":
    which = sys.argv[1:] or ["airline", "supply", "retail"]
    for w in which:
        print(f"seeding {w} ...")
        {"airline": seed_airline, "crew": seed_crew, "supply": seed_supply, "retail": seed_retail}[w]()
    print("done")
