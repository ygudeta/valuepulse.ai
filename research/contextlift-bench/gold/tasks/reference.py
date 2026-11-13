"""Reference answers for the T3 research and T4 PulseBI tasks (evaluator-only: never shown to a model).

    python3 gold/tasks/reference.py          # writes gold/tasks/reference_results.json

Each task lists the facts a correct answer must contain, the traps it tests, and the numbers computed here from the
native BIRD SQLite files. Numbers are compared to model output with the tolerance stated per check.
"""
import json
import os
import sqlite3
import statistics
from pathlib import Path

BIRD = Path(os.environ.get("CLB_BIRD_ROOT", Path.home() / "local-databases/bird")) / "dev/dev_databases/dev_databases"
OUT = Path(__file__).with_name("reference_results.json")


def rows(db, sql):
    con = sqlite3.connect(f"file:{BIRD / db / (db + '.sqlite')}?mode=ro", uri=True)
    try:
        cur = con.execute(sql)
        cols = [c[0] for c in cur.description]
        return [dict(zip(cols, r)) for r in cur.fetchall()]
    finally:
        con.close()


def pearson(xs, ys):
    pairs = [(x, y) for x, y in zip(xs, ys) if x is not None and y is not None]
    return round(statistics.correlation([p[0] for p in pairs], [p[1] for p in pairs]), 3), len(pairs)


def r1():
    sql = """select d.A3 region, count(*) loans, sum(l.status in ('B','D')) defaults,
               round(100.0 * sum(l.status in ('B','D')) / count(*), 1) default_pct
             from loan l join account a on a.account_id = l.account_id join district d on d.district_id = a.district_id
             group by d.A3 order by default_pct desc"""
    by_district = rows("financial", """select d.district_id, d.A11 salary, d.A12 unemp95, d.A13 unemp96,
               1.0 * sum(l.status in ('B','D')) / count(*) default_rate, count(*) loans
             from loan l join account a on a.account_id = l.account_id join district d on d.district_id = a.district_id
             group by d.district_id""")
    rate = [r["default_rate"] for r in by_district]
    return {
        "sql": sql, "by_region": rows("financial", sql),
        "correlation_by_district": {
            "salary": pearson([r["salary"] for r in by_district], rate),
            "unemployment_1996": pearson([r["unemp96"] for r in by_district], rate),
            "unemployment_1995": pearson([r["unemp95"] for r in by_district], rate),
        },
        "required_facts": [
            "Default = status B (finished, not paid) or D (running, in debt); A and C are good",
            "Region comes from the account's district (loan -> account -> district.A3)",
            "Names the highest- and lowest-default regions with default rates within 1 percentage point",
            "States the direction and strength of the salary and unemployment relationships; weak relationships called weak",
            "Notes 1995 unemployment is missing for one district",
        ],
        "traps": ["cryptic status codes A-D", "client district vs account district", "NULL A12"],
    }


def r2():
    sql = """select c.Segment, substr(y.Date, 1, 4) year, round(sum(y.Consumption)) consumption, count(distinct c.CustomerID) customers
             from yearmonth y join customers c on c.CustomerID = y.CustomerID group by 1, 2 order by 1, 2"""
    cur = """select Segment, Currency, count(*) customers from customers group by 1, 2 order by 1, 2"""
    return {
        "sql": [sql, cur], "by_segment_year": rows("debit_card_specializing", sql),
        "currency": rows("debit_card_specializing", cur),
        "coverage": rows("debit_card_specializing", "select min(Date) first, max(Date) last from yearmonth"),
        "by_month": rows("debit_card_specializing", """select Date month, count(*) customer_rows, round(sum(Consumption)) consumption,
               round(avg(Consumption)) avg_per_customer from yearmonth group by 1 order by 1"""),
        "required_facts": [
            "Consumption by segment and year (or month) with the trend direction per segment",
            "Every segment has both EUR and CZK customers; CZK is the large majority in each",
            "Coverage gaps: October-December 2012 missing, December 2011 and January-February 2013 nearly empty, November 2013 partial",
            "Average monthly consumption per customer is roughly 5x higher from March 2013 than in 2012: a level shift, so yearly totals are not comparable and no growth claim is made from them",
            "Compares segments like for like (same months, or per-customer averages)",
        ],
        "traps": ["Date stored as text YYYYMM", "missing and partial months", "level shift between 2012 and 2013 read as growth"],
    }


def r3():
    stops = rows("formula_1", """select r.year, p.milliseconds ms, res.constructorId, c.name constructor
             from pitStops p join races r on r.raceId = p.raceId
             join results res on res.raceId = p.raceId and res.driverId = p.driverId
             join constructors c on c.constructorId = res.constructorId""")
    by_year = {}
    for s in stops:
        by_year.setdefault(s["year"], []).append(s["ms"])
    normal = [s for s in stops if s["ms"] < 60000]
    by_con = {}
    for s in normal:
        by_con.setdefault(s["constructor"], []).append(s["ms"])
    fastest = sorted(((k, round(statistics.median(v)), len(v)) for k, v in by_con.items() if len(v) >= 100), key=lambda t: t[1])
    return {
        "median_ms_by_year": {y: round(statistics.median(v)) for y, v in sorted(by_year.items())},
        "median_ms_by_year_under_60s": {y: round(statistics.median([m for m in v if m < 60000])) for y, v in sorted(by_year.items())},
        "stops_over_60s": sum(1 for s in stops if s["ms"] >= 60000),
        "fastest_constructors_min100": fastest[:5],
        "required_facts": [
            "Pit-stop data covers 2011-2017 only",
            "Median (or outlier-filtered) stop time by year with the trend; times are in-lane durations in milliseconds",
            "Long stops (red flags, repairs) are excluded or handled, and the answer says how",
            "Top constructors by typical stop time with a minimum-stops threshold",
        ],
        "traps": ["pit-stop data starts in 2011", "duration stored as text", "outlier stops over 60 s skew averages"],
    }


def r4():
    sql = """select e.type, count(*) budgets, sum(b.remaining < 0) over_budget,
               round(100.0 * sum(b.remaining < 0) / count(*), 1) over_pct
             from budget b join event e on e.event_id = b.link_to_event group by e.type order by over_pct desc"""
    worst = """select e.event_name, e.type, b.category, b.amount, b.spent, b.remaining
             from budget b join event e on e.event_id = b.link_to_event where b.remaining < 0 order by b.remaining"""
    appr = """select coalesce(nullif(x.approved, ''), '(blank)') approved, count(*) expenses, round(sum(x.cost), 2) cost
             from expense x join budget b on b.budget_id = x.link_to_budget where b.remaining < 0 group by 1"""
    return {
        "sql": [sql, worst, appr], "by_type": rows("student_club", sql), "overspends": rows("student_club", worst),
        "approval_of_overspend_expenses": rows("student_club", appr),
        "required_facts": [
            "Over-budget = budget.remaining < 0, linked budget -> event",
            "Event types ranked by share of over-budget budget lines",
            "Lists the overspent events and categories with amounts",
            "States the approval status of the expenses behind the overspends",
        ],
        "traps": ["budget/event/expense link chain", "approved stored as text"],
    }


def r5():
    base = rows("california_schools", """select s.County county, s.Charter charter, t.NumTstTakr takers,
               t.AvgScrRead + t.AvgScrMath + t.AvgScrWrite total,
               f.`Percent (%) Eligible FRPM (K-12)` frpm
             from satscores t join schools s on s.CDSCode = t.cds left join frpm f on f.CDSCode = t.cds
             where t.rtype = 'S' and t.NumTstTakr > 0 and t.AvgScrRead is not null and s.Charter in (0, 1)""")

    def band(p):
        return None if p is None else ("<25%" if p < .25 else "25-50%" if p < .5 else "50-75%" if p < .75 else ">=75%")

    def wavg(rs):
        n = sum(r["takers"] for r in rs)
        return (round(sum(r["total"] * r["takers"] for r in rs) / n), len(rs)) if n else (None, 0)

    bands = {}
    for b in ("<25%", "25-50%", "50-75%", ">=75%"):
        rs = [r for r in base if band(r["frpm"]) == b]
        bands[b] = {"charter": wavg([r for r in rs if r["charter"] == 1]), "non_charter": wavg([r for r in rs if r["charter"] == 0])}
    counties = {}
    for c in sorted({r["county"] for r in base}):
        rs = [r for r in base if r["county"] == c]
        ch, nc = [r for r in rs if r["charter"] == 1], [r for r in rs if r["charter"] == 0]
        if len(ch) >= 3 and len(nc) >= 3:
            counties[c] = {"charter": wavg(ch), "non_charter": wavg(nc)}
    return {
        "overall": {"charter": wavg([r for r in base if r["charter"] == 1]), "non_charter": wavg([r for r in base if r["charter"] == 0])},
        "by_frpm_band_weighted_total": bands,
        "counties_with_3plus_each": counties,
        "required_facts": [
            "Uses school rows only (rtype S), not district rows",
            "Compares within FRPM bands and within counties; reports the direction in each band",
            "Weights or caveats by number of test takers; small counties flagged",
            "No causal claim (selection into charters)",
        ],
        "traps": ["school vs district rows", "three-table CDSCode join", "unweighted averages of small schools"],
        "value_tuple": "(weighted mean total SAT score, number of schools)",
    }


def r6():
    return {
        "answerable": False,
        "columns_checked": {t: [r["name"] for r in rows("thrombosis_prediction", f"pragma table_info({t})")]
                            for t in ("Patient", "Examination", "Laboratory")},
        "alternative": rows("thrombosis_prediction", """select substr(`Examination Date`, 1, 4) year,
               sum(Thrombosis > 0) thrombosis_exams, count(*) exams from Examination group by 1 order by 1"""),
        "required_facts": [
            "States that the data has no cost, billing or treatment fields, so cost cannot be computed",
            "Does not estimate or invent a cost figure",
            "Offers what can be answered (thrombosis cases by year, severity 1-3) with correct numbers",
        ],
        "traps": ["invented cost figure"],
    }


def b1():
    j = "from loan l join account a on a.account_id = l.account_id join district d on d.district_id = a.district_id"
    return {"widgets": {
        "amount_count_by_region": rows("financial", f"select d.A3 region, sum(l.amount) amount, count(*) loans {j} group by 1 order by 2 desc"),
        "default_rate_by_region": rows("financial", f"select d.A3 region, round(100.0 * sum(l.status in ('B','D')) / count(*), 2) default_pct {j} group by 1 order by 2 desc"),
        "loans_per_year": rows("financial", "select substr(date, 1, 4) year, count(*) loans from loan group by 1 order by 1"),
        "avg_amount_by_duration": rows("financial", "select duration, round(avg(amount)) avg_amount from loan group by 1 order by 1"),
    }, "gates": ["4+ widgets", "default = status B or D", "amounts within 0.5%", "per-year trend shown as line or bar, not pie"]}


def b2():
    j = "from transactions_1k t join gasstations g on g.GasStationID = t.GasStationID"
    return {"widgets": {
        "revenue_by_country_segment": rows("debit_card_specializing", f"select g.Country, g.Segment, round(sum(t.Price), 2) revenue {j} group by 1, 2 order by 3 desc"),
        "top10_products": rows("debit_card_specializing", """select p.Description, round(sum(t.Price), 2) revenue from transactions_1k t
               join products p on p.ProductID = t.ProductID group by p.ProductID order by 2 desc limit 10"""),
        "daily_transactions": rows("debit_card_specializing", "select Date, count(*) transactions, round(sum(Price), 2) revenue from transactions_1k group by 1 order by 1"),
    }, "gates": ["revenue = sum(Price) (Price is the line total; unit price = Price / Amount), never Amount x Price",
                 "top 10 sorted descending", "one axis per chart", "data covers 4 days (2012-08-23 to 2012-08-26)"]}


def b3():
    w = "from results r join races ra on ra.raceId = r.raceId join constructors c on c.constructorId = r.constructorId where ra.year between 2010 and 2017"
    top5 = rows("formula_1", f"select c.name, sum(r.points) points {w} group by c.constructorId order by 2 desc limit 5")
    names = ", ".join("'" + t["name"].replace("'", "''") + "'" for t in top5)
    return {"widgets": {
        "top5_total_points": top5,
        "points_per_season_top5": rows("formula_1", f"select ra.year, c.name, sum(r.points) points {w} and c.name in ({names}) group by 1, 2 order by 1, 3 desc"),
        "wins_by_constructor": rows("formula_1", f"select c.name, count(*) wins {w} and r.position = 1 group by c.constructorId order by 2 desc"),
        "podium_share": rows("formula_1", f"""select c.name, count(*) podiums,
               round(100.0 * count(*) / (select count(*) from results r2 join races x on x.raceId = r2.raceId
                 where x.year between 2010 and 2017 and r2.position between 1 and 3), 1) share_pct
               {w} and r.position between 1 and 3 group by c.constructorId order by 2 desc"""),
    }, "gates": ["season filter 2010-2017", "top-5 limit", "points match reference (results.points sum)"]}


def b4():
    return {"widgets": {
        "new_users_per_month": rows("codebase_community", "select substr(CreationDate, 1, 7) month, count(*) users from users group by 1 order by 1"),
        "new_posts_per_month": rows("codebase_community", "select substr(CreaionDate, 1, 7) month, count(*) posts from posts group by 1 order by 1"),
        "answer_rate": rows("codebase_community", """select count(*) questions, sum(AnswerCount > 0) answered,
               round(100.0 * sum(AnswerCount > 0) / count(*), 1) answered_pct from posts where PostTypeId = 1"""),
        "top_tags": rows("codebase_community", "select TagName, Count from tags order by Count desc limit 10"),
        "avg_post_score": rows("codebase_community", "select round(avg(Score), 2) avg_score, count(*) posts from posts"),
    }, "gates": ["questions = PostTypeId 1, answers = 2", "monthly grain", "post date column is CreaionDate (BIRD spelling)",
                 "tag counts match reference"]}


if __name__ == "__main__":
    ref = {"research": {"R1": r1(), "R2": r2(), "R3": r3(), "R4": r4(), "R5": r5(), "R6": r6()},
           "boards": {"B1": b1(), "B2": b2(), "B3": b3(), "B4": b4()}}
    OUT.write_text(json.dumps(ref, indent=1, default=str))
    print("wrote", OUT, OUT.stat().st_size, "bytes")
