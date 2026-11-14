"""vpbench: ContextLift Bench command line.

  vpbench inventory                       M0 checksums -> docs/inventory.{md,json}
  vpbench splits                          freeze smoke/pilot/final splits -> splits/*.json
  vpbench context --arm C2 --db financial print one context block
  vpbench run --run-id X --split smoke --arms C0,C1 --models mock [--cap 3.00] [--evidence off,on] [--repeats 1]
  vpbench report --run-id X
  vpbench scrub [--env-file F ...]         secret scan; non-zero exit on any hit
  vpbench research --run-id X --models M1,M2 [--repeats 3] [--tasks R1,R2] --cap 2.00   T3 baseline (C1)
  vpbench judge --cap 8.00                 blind cross-grading of T3/T4 outputs
  vpbench bridge --port 8765 --cap 5.00   OpenAI-compatible Composer endpoint for ValuePulse agents (127.0.0.1)
"""
import argparse
import json
import sys

from . import bridge, config, final, judge, research, context, inventory, report, runner, scrub, splits


def main(argv=None):
    ap = argparse.ArgumentParser(prog="vpbench")
    sub = ap.add_subparsers(dest="cmd", required=True)
    sub.add_parser("inventory")
    s = sub.add_parser("splits")
    s.add_argument("--force", action="store_true")
    c = sub.add_parser("context")
    c.add_argument("--arm", required=True)
    c.add_argument("--db", required=True)
    r = sub.add_parser("run")
    r.add_argument("--run-id", required=True)
    r.add_argument("--split", default="smoke")
    r.add_argument("--arms", default="C0,C1")
    r.add_argument("--models", default="mock")
    r.add_argument("--evidence", default="off")
    r.add_argument("--repeats", type=int, default=1)
    r.add_argument("--cap", type=float, default=None, help="USD spend cap; paid calls are refused without one")
    r.add_argument("--concurrency", type=int, default=config.CONCURRENCY)
    r.add_argument("--limit", type=int, default=None, help="only the first N planned calls (smoke tests)")
    p = sub.add_parser("report")
    p.add_argument("--run-id", required=True)
    sc = sub.add_parser("scrub")
    sc.add_argument("--root", default=str(config.ROOT))
    sc.add_argument("--env-file", action="append", default=[])
    rs = sub.add_parser("research")
    rs.add_argument("--run-id", required=True)
    rs.add_argument("--models", required=True)
    rs.add_argument("--repeats", type=int, default=3)
    rs.add_argument("--tasks", default=None)
    rs.add_argument("--cap", type=float, default=None)
    jd = sub.add_parser("judge")
    jd.add_argument("--cap", type=float, default=None)
    sub.add_parser("final")
    b = sub.add_parser("bridge")
    b.add_argument("--port", type=int, default=8765)
    b.add_argument("--cap", type=float, default=None)
    b.add_argument("--log", default="bridge")
    a = ap.parse_args(argv)

    if a.cmd == "inventory":
        inv = inventory.write()
        print(f"{inv['questions']} questions, {len(inv['databases'])} databases -> docs/inventory.md")
    elif a.cmd == "splits":
        print(splits.freeze(force=a.force))
    elif a.cmd == "context":
        print(context.build(a.arm, a.db))
    elif a.cmd == "run":
        models = a.models.split(",")
        unknown = [m for m in models if m not in config.MODELS]
        if unknown:
            sys.exit(f"unknown model(s): {unknown}")
        m = runner.run(a.run_id, a.split, a.arms.split(","), models, tuple(a.evidence.split(",")), a.repeats, a.cap,
                       a.concurrency, a.limit)
        print(json.dumps({k: m[k] for k in ("run_id", "records_written", "records_total", "spent_usd", "stopped_by_budget")}))
        print(report.markdown(a.run_id))
    elif a.cmd == "report":
        print(report.markdown(a.run_id))
    elif a.cmd == "research":
        research.run(a.run_id, a.models.split(","), a.repeats, a.cap, a.tasks.split(",") if a.tasks else None)
    elif a.cmd == "judge":
        judge.run(a.cap)
    elif a.cmd == "final":
        print(final.write())
    elif a.cmd == "bridge":
        print(f"Composer bridge on http://127.0.0.1:{a.port}/v1 (cap {a.cap}); Ctrl+C to stop")
        bridge.serve(a.port, a.cap, a.log)
    elif a.cmd == "scrub":
        hits = scrub.scan(a.root, a.env_file)
        for f, rule in hits:
            print(f"{rule}: {f}")
        print(f"{len(hits)} finding(s)")
        sys.exit(1 if hits else 0)


if __name__ == "__main__":
    main()
