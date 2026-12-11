"""Solver back-ends for DecisionIQ. Templates build one PuLP model; any solver here solves it:

- highs    HiGHS through PuLP (default)
- cbc      COIN-OR CBC through PuLP
- scip     OR-Tools with SCIP (MIP) / GLOP (pure LP), from the model's MPS
- cpsat    OR-Tools CP-SAT, for models whose variables are all integer
- gurobi   Gurobi through gurobipy, with the company's licence (WLS or licence-file parameters)
- cuopt    NVIDIA cuOpt on a cuOpt server (needs an NVIDIA GPU; this service only sends the model)

Every back-end hands the solution back as values on the PuLP variables, so the template's result code is the same
whichever solver ran. "compare" runs every available solver on the same model and keeps the best plan.
"""
from __future__ import annotations

import contextvars
import os
import tempfile
import time
from typing import Any

import pulp

# per request: which solver and its configuration (licence, server)
CURRENT: contextvars.ContextVar[dict] = contextvars.ContextVar("diq_solver", default={"id": "highs", "config": {}})

LABELS = {
    "highs": "HiGHS", "cbc": "COIN-OR CBC", "scip": "OR-Tools · SCIP", "cpsat": "OR-Tools · CP-SAT",
    "gurobi": "Gurobi", "cuopt": "NVIDIA cuOpt (GPU)", "cuopt_dbx": "NVIDIA cuOpt · Databricks GPU",
}
ORDER = ["highs", "scip", "cpsat", "cbc", "gurobi", "cuopt", "cuopt_dbx"]


def _version(sid: str) -> str:
    try:
        if sid == "highs":
            import highspy
            h = highspy.Highs()
            return f"{h.versionMajor()}.{h.versionMinor()}.{h.versionPatch()}" if hasattr(h, "versionMajor") else ""
        if sid in ("scip", "cpsat"):
            import ortools
            return ortools.__version__
        if sid == "cbc":
            return "2.10 (PuLP bundled)"
        if sid == "gurobi":
            import gurobipy as gp
            return ".".join(map(str, gp.gurobi.version()))
        if sid == "cuopt":
            import cuopt_sh_client  # noqa: F401
            return "remote server"
        if sid == "cuopt_dbx":
            return "26.10 on Databricks serverless"
    except Exception:
        return ""
    return ""


def _gurobi_params(config: dict) -> dict:
    """WLS (WLSACCESSID / WLSSECRET / LICENSEID) or a token/compute-server licence, parsed from gurobi.lic text."""
    text = ((config or {}).get("gurobi") or {}).get("license") or ""
    params: dict[str, Any] = {}
    for line in text.splitlines():
        line = line.strip()
        if not line or line.startswith("#") or "=" not in line:
            continue
        k, v = line.split("=", 1)
        k, v = k.strip(), v.strip().strip('"')
        if k.upper() in ("WLSACCESSID", "WLSSECRET", "TOKENSERVER", "CSMANAGER", "CSAPIACCESSID", "CSAPISECRET", "SERVERPASSWORD", "CLOUDACCESSID", "CLOUDSECRETKEY"):
            params[k.upper()] = v
        elif k.upper() in ("LICENSEID", "PORT", "TOKENSERVERPORT"):
            try:
                params[k.upper()] = int(v)
            except ValueError:
                pass
    return params


def catalog(config: dict | None = None) -> list[dict]:
    """Which solvers this service can run now, and why not when it can't."""
    config = config or {}
    out = []
    for sid in ORDER:
        ok, why = True, ""
        try:
            if sid == "highs":
                import highspy  # noqa: F401
            elif sid in ("scip", "cpsat"):
                from ortools.linear_solver.python import model_builder as mb
                ok = mb.Solver("scip" if sid == "scip" else "sat").solver_is_supported()
                why = "" if ok else "OR-Tools is installed without this back-end."
            elif sid == "cbc":
                ok = bool(pulp.PULP_CBC_CMD(msg=False).available())
                why = "" if ok else "CBC binary not found."
            elif sid == "gurobi":
                import gurobipy  # noqa: F401
                if not _gurobi_params(config):
                    ok, why = False, "Upload your Gurobi licence (gurobi.lic: WLS access id, secret and licence id) in Solvers."
            elif sid == "cuopt_dbx":
                d = config.get("cuopt_databricks") or {}
                if not (d.get("host") and d.get("token")):
                    ok, why = False, "Pick a Databricks connection in Solvers: cuOpt then runs as a serverless GPU job (A10 or H100) in that workspace."
            elif sid == "cuopt":
                import cuopt_sh_client  # noqa: F401
                if not ((config.get("cuopt") or {}).get("url")):
                    ok, why = False, "cuOpt runs on an NVIDIA GPU (CUDA). Add the address of a cuOpt server in Solvers; Apple GPUs can't run it."
        except Exception as e:
            ok, why = False, f"Not installed in the DecisionIQ service ({type(e).__name__})."
        out.append({"id": sid, "label": LABELS[sid], "available": ok, "reason": why, "version": _version(sid) if ok else ""})
    return out


# ------------------------------------------------------------------ helpers

def _apply(problem: pulp.LpProblem, values: dict[str, float]) -> None:
    for v in problem.variables():
        v.varValue = values.get(v.name)


def _all_integer(problem: pulp.LpProblem) -> bool:
    return all(v.cat in ("Integer", "Binary") for v in problem.variables())


def _result(sid: str, status: str, seconds: float, problem: pulp.LpProblem, gap=None, bound=None, note: str = "",
            optimal_flag: bool | None = None) -> dict:
    has_plan = status in ("Optimal", "Feasible")
    obj = pulp.value(problem.objective) if has_plan else None
    return {
        "solver": LABELS[sid], "solverId": sid, "version": _version(sid), "status": status, "objective": obj,
        "seconds": round(seconds, 3), "gap": gap, "bound": bound, "note": note,
        "optimal": bool(optimal_flag if optimal_flag is not None else status == "Optimal"),
    }


# ------------------------------------------------------------------ back-ends

def _solve_pulp(sid: str, problem: pulp.LpProblem, time_limit: float, gap_rel: float, mip: bool) -> dict:
    solver = (pulp.HiGHS(msg=False, timeLimit=time_limit, gapRel=gap_rel if mip else None, mip=True) if sid == "highs"
              else pulp.PULP_CBC_CMD(msg=False, timeLimit=time_limit, gapRel=gap_rel if mip else None))
    t0 = time.perf_counter()
    status = problem.solve(solver)
    seconds = time.perf_counter() - t0
    st = pulp.LpStatus.get(status, str(status))
    gap = bound = None
    hit = False
    model = getattr(problem, "solverModel", None) if sid == "highs" else None
    if model is not None:
        try:
            info = model.getInfo()
            if mip:
                gap = info.mip_gap if info.mip_gap < 1e20 else None
                bound = info.mip_dual_bound if abs(info.mip_dual_bound) < 1e20 else None
            hit = "Time limit" in model.modelStatusToString(model.getModelStatus())
        except Exception:
            pass
    if st == "Optimal" and hit:
        st = "Feasible"
    if st == "Not Solved" and pulp.value(problem.objective) is not None:
        st = "Feasible"
    return _result(sid, st, seconds, problem, gap, bound, note="time limit reached" if hit else "")


def _solve_ortools(sid: str, problem: pulp.LpProblem, time_limit: float, gap_rel: float, mip: bool) -> dict:
    from ortools.linear_solver.python import model_builder as mb
    if sid == "cpsat" and not _all_integer(problem):
        cont = sum(1 for v in problem.variables() if v.cat not in ("Integer", "Binary"))
        return _result(sid, "Not applicable", 0.0, problem, note=f"CP-SAT needs all-integer models; this one has {cont:,} continuous variables.")
    path = tempfile.mkstemp(suffix=".mps")[1]
    try:
        problem.writeMPS(path)
        model = mb.Model()
        model.import_from_mps_file(path)
    finally:
        os.unlink(path)
    backend = "sat" if sid == "cpsat" else ("scip" if mip and not _pure_lp(problem) else "glop")
    solver = mb.Solver(backend)
    solver.set_time_limit_in_seconds(time_limit)
    if backend == "scip":
        solver.set_solver_specific_parameters(f"limits/gap = {gap_rel}")
    elif backend == "sat":
        solver.set_solver_specific_parameters(f"relative_gap_limit:{gap_rel}, num_workers:8")
    t0 = time.perf_counter()
    status = solver.solve(model)
    seconds = time.perf_counter() - t0
    name = {mb.SolveStatus.OPTIMAL: "Optimal", mb.SolveStatus.FEASIBLE: "Feasible", mb.SolveStatus.INFEASIBLE: "Infeasible",
            mb.SolveStatus.UNBOUNDED: "Unbounded"}.get(status, "Not Solved")
    if name in ("Optimal", "Feasible"):
        values = {}
        for v in model.get_variables():
            values[v.name] = float(solver.value(v))
        _apply(problem, values)
    bound = gap = None
    try:
        bound = solver.best_objective_bound
        obj = solver.objective_value
        if mip and obj not in (None, 0) and bound is not None:
            gap = abs(obj - bound) / max(1e-9, abs(obj))
    except Exception:
        pass
    note = {"sat": "CP-SAT", "scip": "SCIP", "glop": "GLOP (LP)"}[backend]
    # "Not Solved" with only the backend's name read like a crash: it ran out of time without a plan
    if name == "Not Solved" and seconds >= 0.9 * time_limit:
        name = "Stopped at time limit"
        note = f"{note} · no plan found within the {time_limit:g} s time limit"
    elif name == "Feasible" and seconds >= 0.9 * time_limit:
        note = f"{note} · time limit reached"
    return _result(sid, name, seconds, problem, gap, bound, note=note)


def _pure_lp(problem: pulp.LpProblem) -> bool:
    return not any(v.cat in ("Integer", "Binary") for v in problem.variables())


def _solve_gurobi(problem: pulp.LpProblem, time_limit: float, gap_rel: float, mip: bool, config: dict) -> dict:
    import gurobipy as gp
    params = _gurobi_params(config)
    if not params:
        return _result("gurobi", "Not configured", 0.0, problem, note="No Gurobi licence uploaded.")
    path = tempfile.mkstemp(suffix=".mps")[1]
    try:
        problem.writeMPS(path)
        with gp.Env(params={**params, "OutputFlag": 0}) as env, gp.read(path, env) as m:
            m.Params.TimeLimit = time_limit
            if mip:
                m.Params.MIPGap = gap_rel
            t0 = time.perf_counter()
            m.optimize()
            seconds = time.perf_counter() - t0
            name = {gp.GRB.OPTIMAL: "Optimal", gp.GRB.INFEASIBLE: "Infeasible", gp.GRB.UNBOUNDED: "Unbounded"}.get(m.Status, "")
            if not name:
                name = "Feasible" if m.SolCount > 0 else "Not Solved"
            if m.SolCount > 0:
                _apply(problem, {v.VarName: v.X for v in m.getVars()})
            gap = m.MIPGap if mip and m.SolCount > 0 else None
            bound = m.ObjBound if mip and m.SolCount > 0 else None
            return _result("gurobi", name, seconds, problem, gap, bound)
    except gp.GurobiError as e:
        return _result("gurobi", "Licence error", 0.0, problem, note=str(e)[:200])
    finally:
        if os.path.exists(path):
            os.unlink(path)


def _solve_cuopt(problem: pulp.LpProblem, time_limit: float, gap_rel: float, mip: bool, config: dict) -> dict:
    from urllib.parse import urlparse
    from cuopt_sh_client import CuOptServiceSelfHostClient
    url = ((config.get("cuopt") or {}).get("url") or "").strip()
    if not url:
        return _result("cuopt", "Not configured", 0.0, problem, note="No cuOpt server address (needs an NVIDIA GPU).")
    u = urlparse(url if "://" in url else "http://" + url)
    path = tempfile.mkstemp(suffix=".mps")[1]
    try:
        problem.writeMPS(path)
        client = CuOptServiceSelfHostClient(ip=u.hostname, port=str(u.port or 5000), use_https=u.scheme == "https", timeout_exception=False)
        settings = {"time_limit": time_limit, "mip_relative_gap": gap_rel} if mip else {"time_limit": time_limit}
        t0 = time.perf_counter()
        res = client.get_LP_solve(path, solver_config=settings, response_type="dict")
        seconds = time.perf_counter() - t0
        sol = ((res or {}).get("response") or {}).get("solver_response") or {}
        sol_status = str(sol.get("status", "")).lower()
        values = (sol.get("solution") or {}).get("vars") or {}
        name = "Optimal" if "optimal" in sol_status else ("Feasible" if values else "Not Solved")
        if values:
            _apply(problem, {k: float(v) for k, v in values.items()})
        return _result("cuopt", name, seconds, problem, note=f"cuOpt server {u.hostname}")
    except Exception as e:
        return _result("cuopt", "Unavailable", 0.0, problem, note=f"cuOpt server {url}: {str(e)[:160]}")
    finally:
        if os.path.exists(path):
            os.unlink(path)


def _solve_cuopt_databricks(problem: pulp.LpProblem, time_limit: float, gap_rel: float, mip: bool, config: dict) -> dict:
    import databricks_cuopt as D
    cfg = config.get("cuopt_databricks") or {}
    if not (cfg.get("host") and cfg.get("token")):
        return _result("cuopt_dbx", "Not configured", 0.0, problem, note="No Databricks connection chosen for cuOpt.")
    path = tempfile.mkstemp(suffix=".mps")[1]
    t0 = time.perf_counter()
    try:
        problem.writeMPS(path)
        r = D.solve(path, cfg, time_limit, gap_rel, f"ValuePulse DecisionIQ · {problem.name} · cuOpt")
    except Exception as e:
        row = _result("cuopt_dbx", "Unavailable", time.perf_counter() - t0, problem, note=str(e)[:300])
        row["wall"] = round(time.perf_counter() - t0, 1)
        return row
    finally:
        if os.path.exists(path):
            os.unlink(path)
    values = r["values"]
    if values or r["objective"] is not None:
        _apply(problem, {v.name: 0.0 for v in problem.variables()} | {k: float(v) for k, v in values.items()})
    st = r["status"].lower()
    gap = r.get("mip_gap")
    within = gap is not None and gap <= max(gap_rel, 1e-6) + 1e-9
    name = ("Optimal" if "optimal" in st or ("feasible" in st and (within or not mip)) else "Feasible" if "feasible" in st
            else "Infeasible" if "infeasible" in st else "Not Solved")
    row = _result("cuopt_dbx", name, r["solve_seconds"], problem, gap, r.get("bound"),
                  note=f"{r['gpu'] or D.ACCELERATORS.get(r['accelerator'], r['accelerator'])} · job {r['wall_seconds']:.0f} s end to end · cuOpt {r.get('cuopt_version') or ''}".strip())
    row["url"], row["wall"], row["version"] = r.get("url"), r["wall_seconds"], f"cuOpt {r.get('cuopt_version') or ''} · {D.ACCELERATORS.get(r['accelerator'], r['accelerator'])}"
    return row


def run_one(sid: str, problem: pulp.LpProblem, time_limit: float, gap_rel: float, mip: bool, config: dict) -> dict:
    if sid in ("highs", "cbc"):
        return _solve_pulp(sid, problem, time_limit, gap_rel, mip)
    if sid in ("scip", "cpsat"):
        return _solve_ortools(sid, problem, time_limit, gap_rel, mip)
    if sid == "gurobi":
        return _solve_gurobi(problem, time_limit, gap_rel, mip, config)
    if sid == "cuopt":
        return _solve_cuopt(problem, time_limit, gap_rel, mip, config)
    if sid == "cuopt_dbx":
        return _solve_cuopt_databricks(problem, time_limit, gap_rel, mip, config)
    raise ValueError(f"Unknown solver '{sid}'.")


def best(rows: list[dict], minimize: bool) -> dict | None:
    """The plan to keep: a proven optimum before a feasible one, then the better objective, then the faster solve."""
    with_plan = [r for r in rows if r.get("objective") is not None and r["status"] in ("Optimal", "Feasible")]
    if not with_plan:
        return None
    sign = 1 if minimize else -1
    return sorted(with_plan, key=lambda r: (round(sign * r["objective"], 6), 0 if r["status"] == "Optimal" else 1, r["seconds"]))[0]
