"""Frozen, seeded, disjoint question splits.

smoke  11 questions, 1 per database (plumbing check; may overlap the pilot)
pilot  15 questions, 1 per database + 4 more, mixed difficulty
final  125 questions, ~11 per database, each database's natural difficulty mix; disjoint from pilot and smoke

A split file holds question IDs and public fields only, never SQL. Re-running with the same seed reproduces it exactly,
and `freeze` refuses to overwrite an existing file.
"""
import json
import random
from collections import defaultdict

from . import config, data

DIFFS = ("simple", "moderate", "challenging")


def _alloc(total, weights):
    """Largest-remainder allocation of `total` across keys in proportion to `weights`."""
    s = sum(weights.values())
    raw = {k: total * w / s for k, w in weights.items()}
    out = {k: int(v) for k, v in raw.items()}
    for k in sorted(raw, key=lambda k: (raw[k] - out[k], k), reverse=True)[: total - sum(out.values())]:
        out[k] += 1
    return out


def make(seed=config.SEED):
    rng = random.Random(seed)
    by_db = defaultdict(list)
    for q in data.questions():
        by_db[q["db_id"]].append(q)
    dbs = sorted(by_db)
    for db in dbs:
        by_db[db].sort(key=lambda q: q["question_id"])
        rng.shuffle(by_db[db])
    used = set()

    def take(db, n, diff_mix=True):
        pool = [q for q in by_db[db] if q["question_id"] not in used]
        if not diff_mix:
            picked = pool[:n]
        else:
            counts = defaultdict(int)
            for q in pool:
                counts[q["difficulty"]] += 1
            want = _alloc(n, {d: counts[d] for d in DIFFS if counts[d]})
            picked = []
            for d, k in want.items():
                picked += [q for q in pool if q["difficulty"] == d][:k]
        used.update(q["question_id"] for q in picked)
        return picked

    # pilot: 1 per database, then 4 extra from the 4 databases with the most questions, rotating difficulty
    pilot = [take(db, 1, diff_mix=False)[0] for db in dbs]
    largest = sorted(dbs, key=lambda d: (-len(by_db[d]), d))[:4]
    for i, db in enumerate(largest):
        want = DIFFS[(i % 2) + 1]  # moderate / challenging, so the pilot is not all simple
        q = next(q for q in by_db[db] if q["question_id"] not in used and q["difficulty"] == want)
        used.add(q["question_id"])
        pilot.append(q)
    smoke = pilot[: len(dbs)]

    # final: 125 = 11 per database + 4 extra to the 4 largest databases, natural difficulty mix per database
    per_db = {db: 11 + (1 if db in largest else 0) for db in dbs}
    final = [q for db in dbs for q in take(db, per_db[db])]
    # final2 (added Nov 14, 2026 for the value-dictionary re-test): a second disjoint 125 drawn the same way, so changes
    # made after reading results on `final` are tested on questions nobody has looked at
    final2 = [q for db in dbs for q in take(db, per_db[db])]
    # final3 (added Nov 14, 2026 for the profile/layout test): a third disjoint 125
    final3 = [q for db in dbs for q in take(db, per_db[db])]
    # final4 (Nov 14): fourth disjoint 125 for the per-task context test (final3 informed earlier design choices)
    final4 = [q for db in dbs for q in take(db, per_db[db])]
    # final5 (Nov 16): fifth disjoint 125 for the structured-columns test
    final5 = [q for db in dbs for q in take(db, per_db[db])]
    return {"smoke": smoke, "pilot": pilot, "final": final, "final2": final2, "final3": final3, "final4": final4, "final5": final5}


def freeze(seed=config.SEED, force=False):
    config.SPLITS.mkdir(parents=True, exist_ok=True)
    made = make(seed)
    ids = {k: {q["question_id"] for q in v} for k, v in made.items()}
    assert not ids["final"] & ids["pilot"], "final overlaps pilot"
    assert not ids["final2"] & (ids["final"] | ids["pilot"]), "final2 overlaps final or pilot"
    assert not ids["final3"] & (ids["final"] | ids["final2"] | ids["pilot"]), "final3 overlaps an earlier split"
    assert not ids["final4"] & (ids["final"] | ids["final2"] | ids["final3"] | ids["pilot"]), "final4 overlaps an earlier split"
    assert not ids["final5"] & (ids["final"] | ids["final2"] | ids["final3"] | ids["final4"] | ids["pilot"]), "final5 overlaps an earlier split"
    written = {}
    for name, qs in made.items():
        path = config.SPLITS / f"{name}.json"
        body = {"split": name, "seed": seed, "source": "BIRD dev_20240627 dev.json", "count": len(qs),
                "questions": sorted(qs, key=lambda q: q["question_id"])}
        if path.exists() and not force:
            old = json.loads(path.read_text())
            if [q["question_id"] for q in old["questions"]] != [q["question_id"] for q in body["questions"]]:
                raise RuntimeError(f"{path} is frozen and differs from a fresh draw; refusing to overwrite")
        path.write_text(json.dumps(body, indent=1, ensure_ascii=False))
        written[name] = len(qs)
    return written


def load(name):
    return json.loads((config.SPLITS / f"{name}.json").read_text())["questions"]
