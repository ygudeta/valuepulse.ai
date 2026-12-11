"""Decision rules: operating rules that live in the certified ontology (crew duty limits, driver hours of service, labor
rules) and that DecisionIQ templates enforce when they build a plan.

A rule is data, not code:
    {"id", "name", "kind", "params": {...}, "severity": "hard" | "soft", "penalty", "enabled",
     "pack", "citation", "description", "appliesTo"}

`kind` is one of the small set of rule shapes below. Each shape is checked on a *duty*: one continuous period of work
for one person (a pilot's flight duty period, a driver's shift), made of tasks (flight legs, driving stints). Templates
that plan duties (crew recovery) check every candidate duty against every rule before the solver sees it, so rules
that are not linear (FAA limits that depend on report time and segment count) are applied exactly.

The packs below are starting points that a person reviews and certifies with the ontology; they cite the regulation
they encode and must be checked against the current text before certification.
"""
from __future__ import annotations

from dataclasses import dataclass, field
from datetime import datetime, timedelta
from typing import Any

# ------------------------------------------------------------------ rule shapes
KINDS: dict[str, dict] = {
    "qualification": {
        "label": "Must be qualified for the task",
        "description": "Every task in the duty needs a qualification the person holds (for example a type rating for the aircraft).",
        "params": [],
    },
    "max_tasks_in_duty": {
        "label": "Max tasks in one duty",
        "description": "Upper limit on the number of tasks (segments, stops) in one duty.",
        "params": [{"name": "limit", "label": "Max tasks", "unit": "tasks"}],
    },
    "max_duty_span": {
        "label": "Max duty length",
        "description": "From report to release. The limit can depend on report time and number of tasks (a lookup table).",
        "params": [{"name": "limit", "label": "Max hours", "unit": "h"}, {"name": "table", "label": "Limit by report time"}],
    },
    "max_work_in_duty": {
        "label": "Max work time in one duty",
        "description": "Flight time or driving time inside one duty. The limit can depend on report time.",
        "params": [{"name": "limit", "label": "Max hours", "unit": "h"}, {"name": "table", "label": "Limit by report time"}],
    },
    "min_rest_before_duty": {
        "label": "Min rest before a duty",
        "description": "Hours between the end of the previous duty and the report time of the next one.",
        "params": [{"name": "limit", "label": "Min hours", "unit": "h"}],
    },
    "max_work_rolling": {
        "label": "Max work in a rolling window",
        "description": "Work time (task time) or duty time over any window of the given length, including past duties.",
        "params": [{"name": "limit", "label": "Max hours", "unit": "h"}, {"name": "windowHours", "label": "Window", "unit": "h"},
                   {"name": "measure", "label": "Counts", "options": ["work", "duty"]}],
    },
    "min_time_off_in_window": {
        "label": "Min continuous time off in a window",
        "description": "At least one continuous period free from duty of the given length inside the window.",
        "params": [{"name": "limit", "label": "Min hours off", "unit": "h"}, {"name": "windowHours", "label": "Window", "unit": "h"}],
    },
    "max_duties_in_window": {
        "label": "Max working days in a window",
        "description": "Number of duties (shifts, working days) in any window of the given length, including past duties.",
        "params": [{"name": "limit", "label": "Max days", "unit": "days"}, {"name": "windowHours", "label": "Window", "unit": "h"}],
    },
    "max_consecutive_duty_days": {
        "label": "Max consecutive working days",
        "description": "Calendar days in a row with a duty.",
        "params": [{"name": "limit", "label": "Max days in a row", "unit": "days"}],
    },
    "max_capacity_utilization": {
        "label": "Max capacity utilization",
        "description": "Plan at most this share of a capacity (plant, lane or warehouse), keeping a buffer.",
        "params": [{"name": "limit", "label": "Max utilization", "unit": "%"}],
    },
    "max_source_share": {
        "label": "Max share from one source",
        "description": "No single source (plant, supplier) may supply more than this share of a product (dual sourcing).",
        "params": [{"name": "limit", "label": "Max share", "unit": "%"}],
    },
    "min_fill_rate": {
        "label": "Min fill rate",
        "description": "Serve at least this share of demand for each market and product.",
        "params": [{"name": "limit", "label": "Min fill rate", "unit": "%"}],
    },
    "max_continuous_work": {
        "label": "Max continuous work before a break",
        "description": "Work without a break of the given length (for example 30 minutes after 8 hours of driving).",
        "params": [{"name": "limit", "label": "Max hours", "unit": "h"}, {"name": "breakMinutes", "label": "Break", "unit": "min"}],
    },
}

# ------------------------------------------------------------------ rule packs
_FAA_TABLE_B = [  # 14 CFR 117 Table B, unaugmented FDP (hours) by scheduled report time (acclimated) and segments 1..7+
    {"from": "00:00", "to": "03:59", "limits": [9, 9, 9, 9, 9, 9, 9]},
    {"from": "04:00", "to": "04:59", "limits": [10, 10, 10, 10, 9, 9, 9]},
    {"from": "05:00", "to": "05:59", "limits": [12, 12, 12, 12, 11.5, 11, 10.5]},
    {"from": "06:00", "to": "06:59", "limits": [13, 13, 12, 12, 11.5, 11, 10.5]},
    {"from": "07:00", "to": "11:59", "limits": [14, 14, 13, 13, 12.5, 12, 11.5]},
    {"from": "12:00", "to": "12:59", "limits": [13, 13, 13, 13, 12.5, 12, 11.5]},
    {"from": "13:00", "to": "16:59", "limits": [12, 12, 12, 12, 11.5, 11, 10.5]},
    {"from": "17:00", "to": "21:59", "limits": [12, 12, 11, 11, 10, 9, 9]},
    {"from": "22:00", "to": "22:59", "limits": [11, 11, 10, 10, 9, 9, 9]},
    {"from": "23:00", "to": "23:59", "limits": [10, 10, 10, 9, 9, 9, 9]},
]
_FAA_TABLE_A = [  # 14 CFR 117 Table A, max flight time (hours), unaugmented, by report time
    {"from": "00:00", "to": "04:59", "limit": 8},
    {"from": "05:00", "to": "19:59", "limit": 9},
    {"from": "20:00", "to": "23:59", "limit": 8},
]


def _r(pack, rid, name, kind, params, citation, description, severity="hard"):
    return {"id": f"{pack}.{rid}", "pack": pack, "name": name, "kind": kind, "params": params, "severity": severity,
            "penalty": None, "enabled": True, "citation": citation, "description": description}


PACKS: list[dict] = [
    {
        "id": "labor-company",
        "name": "Labor policy · hourly workforce (company template)",
        "appliesTo": ["employee", "staff", "associate", "worker", "team member"],
        "description": "Starting values for an hourly workforce. Set each limit to your labor agreement or local law, or link it to "
                       "the value in your own policy table (From data), then certify.",
        "source": None,
        "rules": [
            _r("labor-company", "max-hours-week", "Max scheduled hours per week", "max_work_rolling",
               {"limit": 48, "windowHours": 168, "measure": "work", "unit": "h"}, "Company policy", "Hard cap on scheduled hours in any 7 days."),
            {**_r("labor-company", "overtime-40", "Overtime above 40 hours per week", "max_work_rolling",
                  {"limit": 40, "windowHours": 168, "measure": "work", "unit": "h"}, "FLSA, 29 U.S.C. 207",
                  "Hours above 40 in a workweek are paid at time and a half: allowed, at the overtime premium per hour.", severity="soft"),
             "penalty": 10.0},
            _r("labor-company", "rest-between-shifts", "Minimum rest between shifts", "min_rest_before_duty", {"limit": 11, "unit": "h"},
               "Company policy", "Hours between the end of one shift and the start of the next."),
            _r("labor-company", "workdays-week", "Max working days per week", "max_duties_in_window",
               {"limit": 5, "windowHours": 168, "unit": "days"}, "Company policy", "Working days in any 7 days."),
            _r("labor-company", "consecutive-days", "Max consecutive working days", "max_consecutive_duty_days",
               {"limit": 6, "unit": "days"}, "Company policy", "Days in a row with a shift."),
        ],
    },
    {
        "id": "faa-part-117",
        "name": "FAA Part 117 · flightcrew duty and rest",
        "appliesTo": ["crew", "pilot", "flight crew", "crew member", "flightcrew"],
        "description": "Flight and duty limits and rest requirements for flightcrew members in US passenger operations "
                       "(two-pilot, unaugmented, acclimated). Verify every value against the current 14 CFR Part 117 before certifying.",
        "source": "https://www.ecfr.gov/current/title-14/chapter-I/subchapter-G/part-117",
        "rules": [
            _r("faa-part-117", "type-rating", "Qualified on the aircraft type", "qualification", {},
               "14 CFR 121.433 / 61.31", "Each pilot must hold a current qualification for the aircraft type of every leg."),
            _r("faa-part-117", "fdp-table-b", "Flight duty period limit (Table B)", "max_duty_span", {"table": _FAA_TABLE_B, "unit": "h"},
               "14 CFR 117.13, Table B", "Maximum FDP by scheduled report time and number of flight segments (unaugmented, acclimated)."),
            _r("faa-part-117", "flight-time-table-a", "Flight time limit (Table A)", "max_work_in_duty", {"table": _FAA_TABLE_A, "unit": "h"},
               "14 CFR 117.11, Table A", "Maximum flight time in one FDP by report time (unaugmented): 8 or 9 hours."),
            _r("faa-part-117", "rest-10h", "10 hours rest before a flight duty period", "min_rest_before_duty", {"limit": 10, "unit": "h"},
               "14 CFR 117.25(e)", "At least 10 consecutive hours of rest immediately before beginning a reserve or flight duty period."),
            _r("faa-part-117", "flight-100-672", "100 flight hours in any 672 hours", "max_work_rolling",
               {"limit": 100, "windowHours": 672, "measure": "work", "unit": "h"}, "14 CFR 117.23(b)(1)",
               "No more than 100 hours of flight time in any 672 consecutive hours."),
            _r("faa-part-117", "fdp-60-168", "60 FDP hours in any 168 hours", "max_work_rolling",
               {"limit": 60, "windowHours": 168, "measure": "duty", "unit": "h"}, "14 CFR 117.23(c)(1)",
               "No more than 60 flight duty period hours in any 168 consecutive hours."),
            _r("faa-part-117", "fdp-190-672", "190 FDP hours in any 672 hours", "max_work_rolling",
               {"limit": 190, "windowHours": 672, "measure": "duty", "unit": "h"}, "14 CFR 117.23(c)(2)",
               "No more than 190 flight duty period hours in any 672 consecutive hours."),
            _r("faa-part-117", "off-30-168", "30 consecutive hours free in any 168 hours", "min_time_off_in_window",
               {"limit": 30, "windowHours": 168, "unit": "h"}, "14 CFR 117.25(b)",
               "At least 30 consecutive hours free from all duty within the past 168 consecutive hours before an FDP."),
        ],
    },
    {
        "id": "fmcsa-hos",
        "name": "FMCSA Hours of Service · property-carrying drivers",
        "appliesTo": ["driver", "trucker", "truck driver", "operator"],
        "description": "Hours-of-service limits for property-carrying commercial motor vehicle drivers. "
                       "Verify every value against the current 49 CFR 395.3 before certifying.",
        "source": "https://www.ecfr.gov/current/title-49/subtitle-B/chapter-III/subchapter-B/part-395/section-395.3",
        "rules": [
            _r("fmcsa-hos", "driving-11h", "11 hours driving", "max_work_in_duty", {"limit": 11, "unit": "h"},
               "49 CFR 395.3(a)(3)", "No more than 11 hours of driving after 10 consecutive hours off duty."),
            _r("fmcsa-hos", "window-14h", "14-hour on-duty window", "max_duty_span", {"limit": 14, "unit": "h"},
               "49 CFR 395.3(a)(2)", "No driving beyond the 14th hour after coming on duty following 10 hours off."),
            _r("fmcsa-hos", "off-10h", "10 consecutive hours off duty", "min_rest_before_duty", {"limit": 10, "unit": "h"},
               "49 CFR 395.3(a)(1)", "At least 10 consecutive hours off duty before driving."),
            _r("fmcsa-hos", "duty-60-7", "60 hours on duty in 7 days", "max_work_rolling",
               {"limit": 60, "windowHours": 168, "measure": "duty", "unit": "h"}, "49 CFR 395.3(b)(1)",
               "No driving after 60 hours on duty in 7 consecutive days (carriers not operating every day)."),
            _r("fmcsa-hos", "break-30m", "30-minute break after 8 hours driving", "max_continuous_work",
               {"limit": 8, "breakMinutes": 30, "unit": "h"}, "49 CFR 395.3(a)(3)(ii)",
               "A break of at least 30 consecutive minutes after 8 cumulative hours of driving without one."),
        ],
    },
]


PACKS.append({
    "id": "supply-company",
    "name": "Supply policy · network planning (company template)",
    "appliesTo": ["plant dc lane", "lane", "plant product", "plant", "distribution center", "demand forecast", "market"],
    "description": "Planning guardrails for a make-and-distribute network: capacity buffers, dual sourcing and service levels. "
                   "Set each limit to your planning policy or link it to your own policy table (From data), then certify.",
    "source": None,
    "rules": [
        _r("supply-company", "lane-buffer", "Max lane utilization", "max_capacity_utilization", {"limit": 90, "unit": "%"},
           "Company planning policy", "Keep 10% of every plant-to-DC lane free for expedites."),
        _r("supply-company", "plant-buffer", "Max plant utilization", "max_capacity_utilization", {"limit": 95, "unit": "%"},
           "Company planning policy", "Plan at most 95% of each plant's weekly capacity."),
        _r("supply-company", "dual-sourcing", "Max share from one plant", "max_source_share", {"limit": 70, "unit": "%"},
           "Company sourcing policy", "No plant supplies more than 70% of a product when another plant can make it."),
        {**_r("supply-company", "fill-rate", "Min fill rate per market", "min_fill_rate", {"limit": 95, "unit": "%"},
              "Customer service policy", "Serve at least 95% of each market's demand; each unit below costs the penalty.", severity="soft"),
         "penalty": 150.0},
    ],
})


_HINTS = {
    "supply-company.lane-buffer": ["plant dc lane", "inbound lane", "lane"],
    "supply-company.plant-buffer": ["plant product", "plant capability", "capability"],
    "supply-company.dual-sourcing": ["plant product", "plant capability", "capability"],
    "supply-company.fill-rate": ["demand forecast", "demand", "market"],
}
_SOURCES = {  # the regulation a rule cites; company-policy rules have none (their source is the customer's own policy)
    "labor-company.overtime-40": "https://www.dol.gov/agencies/whd/overtime",
}
for _p in PACKS:
    regulatory = _p["id"] in ("faa-part-117", "fmcsa-hos")
    for _rule in _p["rules"]:
        # the entity each rule belongs on (by name); the pack-level choice is the fallback
        _rule["appliesToHint"] = _HINTS.get(_rule["id"], _p["appliesTo"])
        _rule["source"] = _SOURCES.get(_rule["id"]) or (_p.get("source") if regulatory else None)


# ------------------------------------------------------------------ conditions
def _num(v):
    try:
        return float(v)
    except (TypeError, ValueError):
        return None


def matches(rule: dict, row: dict) -> bool:
    """True when the row (a subject record) meets every "applies when" condition of the rule.
    Conditions: params.when = [{"field": "x_<column>", "attribute", "op": "=|!=|>|>=|<|<=|in", "value"}]."""
    for c in (rule.get("params") or {}).get("when") or []:
        tf = c.get("templateField")
        have = row.get(tf) if tf and tf in row else row.get(c.get("field"))
        want, op = c.get("value"), (c.get("op") or "=")
        if op == "in":
            options = [str(x).strip().lower() for x in (want if isinstance(want, list) else str(want).split(","))]
            if str(have).strip().lower() not in options:
                return False
            continue
        a, b = _num(have), _num(want)
        if a is not None and b is not None and op in (">", ">=", "<", "<="):
            ok = {">": a > b, ">=": a >= b, "<": a < b, "<=": a <= b}[op]
        else:
            same = (a == b) if (a is not None and b is not None) else str(have).strip().lower() == str(want).strip().lower()
            ok = same if op == "=" else (not same) if op == "!=" else False
        if not ok:
            return False
    return True


def describe_when(rule: dict) -> str:
    w = (rule.get("params") or {}).get("when") or []
    return " and ".join(f"{c.get('attribute') or c.get('field')} {c.get('op') or '='} {c.get('value')}" for c in w)


# ------------------------------------------------------------------ checking
@dataclass
class Task:
    id: str
    start: datetime
    end: datetime
    work_minutes: float  # flight / driving time
    needs: str | None = None  # qualification needed (aircraft type, vehicle class)


@dataclass
class Person:
    id: str
    qualifications: set[str] = field(default_factory=set)
    history: list[tuple[datetime, datetime, float]] = field(default_factory=list)  # (report, release, work minutes)


@dataclass
class Duty:
    tasks: list[Task]
    report_minutes: float = 60  # report before the first task
    release_minutes: float = 0  # after the last task

    @property
    def report(self) -> datetime:
        return self.tasks[0].start - timedelta(minutes=self.report_minutes)

    @property
    def release(self) -> datetime:
        return self.tasks[-1].end + timedelta(minutes=self.release_minutes)

    @property
    def span_h(self) -> float:
        return (self.release - self.report).total_seconds() / 3600

    @property
    def work_h(self) -> float:
        return sum(t.work_minutes for t in self.tasks) / 60


def _hhmm(s: str) -> int:
    h, m = s.split(":")
    return int(h) * 60 + int(m)


def _lookup(params: dict, when: datetime, tasks: int) -> float | None:
    """The limit for this report time (and task count) from the rule's table, else its flat limit."""
    table = params.get("table")
    if table:
        minute = when.hour * 60 + when.minute
        for row in table:
            if _hhmm(row["from"]) <= minute <= _hhmm(row["to"]):
                if "limits" in row:
                    lim = row["limits"]
                    return float(lim[min(tasks, len(lim)) - 1])
                return float(row["limit"])
    lim = params.get("limit")
    return float(lim) if lim is not None else None


def enforced(rule: dict) -> bool:
    return bool(rule.get("enabled", True)) and rule.get("kind") in CHECKS


def check(rule: dict, duty: Duty, person: Person) -> str | None:
    """None when the duty complies, else a short reason with the numbers."""
    fn = CHECKS.get(rule.get("kind"))
    return fn(rule.get("params") or {}, duty, person) if fn else None


class Violation(str):
    """A rule violation message that also carries how far over the limit it is (hours, days, tasks; 1 when not measurable)."""
    excess: float = 1.0


def _v(msg: str, excess: float = 1.0) -> Violation:
    v = Violation(msg)
    v.excess = max(0.0, float(excess))
    return v


def _qualification(p, duty, person):
    missing = sorted({t.needs for t in duty.tasks if t.needs and t.needs not in person.qualifications})
    return _v(f"not qualified on {', '.join(missing)}", len(missing)) if missing else None


def _max_tasks(p, duty, person):
    lim = p.get("limit")
    return _v(f"{len(duty.tasks)} tasks > {lim:g}", len(duty.tasks) - float(lim)) if lim is not None and len(duty.tasks) > float(lim) else None


def _max_span(p, duty, person):
    lim = _lookup(p, duty.report, len(duty.tasks))
    return _v(f"duty {duty.span_h:.1f} h > {lim:g} h limit (report {duty.report:%H:%M}, {len(duty.tasks)} tasks)", duty.span_h - lim) \
        if lim is not None and duty.span_h > lim + 1e-9 else None


def _max_work(p, duty, person):
    lim = _lookup(p, duty.report, len(duty.tasks))
    return _v(f"work {duty.work_h:.1f} h > {lim:g} h limit (report {duty.report:%H:%M})", duty.work_h - lim) \
        if lim is not None and duty.work_h > lim + 1e-9 else None


def _min_rest(p, duty, person):
    lim = float(p.get("limit") or 0)
    before = [rel for rep, rel, _ in person.history if rel <= duty.report]
    if not before:
        return None
    rest = (duty.report - max(before)).total_seconds() / 3600
    return _v(f"only {rest:.1f} h rest since previous release (needs {lim:g} h)", lim - rest) if rest < lim - 1e-9 else None


def _rolling(p, duty, person):
    lim, win = float(p.get("limit") or 0), float(p.get("windowHours") or 0)
    measure = p.get("measure") or "work"
    end = duty.release
    start = end - timedelta(hours=win)
    total = duty.work_h if measure == "work" else duty.span_h
    for rep, rel, work_min in person.history:
        if rel <= start or rep >= duty.report:
            continue
        if measure == "work":
            # work is spread over the duty: count the share inside the window
            span = max((rel - rep).total_seconds(), 1)
            inside = (min(rel, end) - max(rep, start)).total_seconds()
            total += work_min / 60 * max(0.0, inside) / span
        else:
            total += max(0.0, (min(rel, end) - max(rep, start)).total_seconds() / 3600)
    what = "flight/task" if measure == "work" else "duty"
    return _v(f"{total:.1f} {what} hours in {win:g} h > {lim:g}", total - lim) if total > lim + 1e-9 else None


def _time_off(p, duty, person):
    lim, win = float(p.get("limit") or 0), float(p.get("windowHours") or 0)
    end = duty.report  # free time is counted before the duty starts
    start = duty.release - timedelta(hours=win)
    busy = sorted((max(rep, start), min(rel, end)) for rep, rel, _ in person.history if rel > start and rep < end)
    best, cursor = 0.0, start
    for a, b in busy:
        best = max(best, (a - cursor).total_seconds() / 3600)
        cursor = max(cursor, b)
    best = max(best, (end - cursor).total_seconds() / 3600)
    return _v(f"longest time off in the last {win:g} h is {best:.1f} h (needs {lim:g} h)", lim - best) if best < lim - 1e-9 else None


def _duties_in_window(p, duty, person):
    lim, win = float(p.get("limit") or 0), float(p.get("windowHours") or 168)
    start = duty.release - timedelta(hours=win)
    n = 1 + sum(1 for rep, rel, _ in person.history if rel > start and rep < duty.report)
    return _v(f"{n} duties in {win:g} h > {lim:g}", n - lim) if n > lim + 1e-9 else None


def _consecutive(p, duty, person):
    lim = float(p.get("limit") or 0)
    days = {rep.date() for rep, rel, _ in person.history} | {duty.report.date()}
    run, d = 0, duty.report.date()
    while d in days:
        run += 1
        d -= timedelta(days=1)
    return _v(f"{run} days in a row > {lim:g}", run - lim) if run > lim + 1e-9 else None


CHECKS = {
    "qualification": _qualification,
    "max_tasks_in_duty": _max_tasks,
    "max_duty_span": _max_span,
    "max_work_in_duty": _max_work,
    "min_rest_before_duty": _min_rest,
    "max_work_rolling": _rolling,
    "min_time_off_in_window": _time_off,
    "max_duties_in_window": _duties_in_window,
    "max_consecutive_duty_days": _consecutive,
}


def evaluate(rules: list[dict], duty: Duty, person: Person) -> tuple[list[tuple[dict, str]], list[tuple[dict, str]]]:
    """(hard violations, soft violations) of the enabled, enforceable rules."""
    hard, soft = [], []
    for r in rules:
        if not enforced(r):
            continue
        why = check(r, duty, person)
        if why:
            (soft if r.get("severity") == "soft" else hard).append((r, why))
    return hard, soft


def describe(rule: dict) -> str:
    p = rule.get("params") or {}
    if p.get("table"):
        return "by report time (table)"
    bits = []
    if p.get("limit") is not None:
        bits.append(f"{p['limit']:g} {p.get('unit') or ''}".strip())
    if p.get("windowHours"):
        bits.append(f"in {p['windowHours']:g} h")
    return " ".join(bits)


def catalog() -> dict[str, Any]:
    return {"kinds": KINDS, "packs": PACKS}
