"""NVIDIA cuOpt on Databricks serverless GPU (AI Runtime): the model goes to the workspace as MPS, a one-time job runs
the cuOpt notebook on an A10/H100, and the solution comes back as variable values.

The notebook (cuopt_databricks_notebook.py, kept next to this file) installs cuOpt, preloads NCCL from the Databricks
image (cuOpt's math library needs it and serverless doesn't put it on the loader path), reads the MPS with
cuopt.linear_programming.ParseMps and returns {status, objective, values, milp_stats, gpu, …} via dbutils.notebook.exit.
"""
from __future__ import annotations

import base64
import json
import os
import time
import urllib.error
import urllib.request

NOTEBOOK = os.path.join(os.path.dirname(os.path.abspath(__file__)), "cuopt_databricks_notebook.py")
ACCELERATORS = {"GPU_1xA10": "A10 (24 GB)", "GPU_1xH100": "H100 (80 GB)"}


class DatabricksError(RuntimeError):
    pass


def _api(host: str, token: str, method: str, path: str, body: dict | None = None, timeout: float = 120):
    req = urllib.request.Request(host.rstrip("/") + path, method=method, data=json.dumps(body).encode() if body is not None else None,
                                 headers={"Authorization": f"Bearer {token}", "Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            return json.loads(r.read() or b"null")
    except urllib.error.HTTPError as e:
        raise DatabricksError(f"{method} {path}: HTTP {e.code} {e.read()[:300].decode(errors='replace')}") from e


def solve(mps_path: str, cfg: dict, time_limit: float, gap_rel: float, run_name: str) -> dict:
    """Returns {status, objective, values, solve_seconds, wall_seconds, gpu, url, run_id, cuopt_version, mip_gap}."""
    host = cfg["host"] if cfg["host"].startswith("http") else "https://" + cfg["host"]
    token, accel = cfg["token"], cfg.get("accelerator") or "GPU_1xA10"
    t_wall = time.perf_counter()
    me = _api(host, token, "GET", "/api/2.0/preview/scim/v2/Me")["userName"]
    folder = f"/Users/{me}/valuepulse-decisioniq"
    _api(host, token, "POST", "/api/2.0/workspace/mkdirs", {"path": folder})
    with open(NOTEBOOK, "rb") as fh:
        _api(host, token, "POST", "/api/2.0/workspace/import", {"path": f"{folder}/cuopt_solve", "format": "SOURCE", "language": "PYTHON",
                                                               "overwrite": True, "content": base64.b64encode(fh.read()).decode()})
    name = f"model_{int(time.time() * 1000)}.mps"
    with open(mps_path, "rb") as fh:
        _api(host, token, "POST", "/api/2.0/workspace/import", {"path": f"{folder}/{name}", "format": "AUTO", "overwrite": True,
                                                               "content": base64.b64encode(fh.read()).decode()}, timeout=300)
    try:
        run = _api(host, token, "POST", "/api/2.1/jobs/runs/submit", {
            "run_name": run_name[:100],
            "environments": [{"environment_key": "gpu", "spec": {"environment_version": "4"}}],
            "tasks": [{"task_key": "cuopt", "environment_key": "gpu", "compute": {"hardware_accelerator": accel},
                       "notebook_task": {"notebook_path": f"{folder}/cuopt_solve",
                                         "base_parameters": {"mps_path": f"/Workspace{folder}/{name}", "time_limit": str(time_limit), "gap": str(gap_rel)}}}],
        })
        rid = run["run_id"]
        # serverless start-up + installing cuOpt take minutes; the solve itself is bounded by the time limit
        deadline = time.time() + time_limit + float(cfg.get("startupAllowance") or 1200)
        while True:
            st = _api(host, token, "GET", f"/api/2.1/jobs/runs/get?run_id={rid}")
            life = st["state"].get("life_cycle_state")
            if life in ("TERMINATED", "SKIPPED", "INTERNAL_ERROR"):
                break
            if time.time() > deadline:
                try:
                    _api(host, token, "POST", "/api/2.1/jobs/runs/cancel", {"run_id": rid})
                finally:
                    raise DatabricksError(f"cuOpt job {rid} did not finish within {int(deadline - t_wall)} s and was cancelled.")
            time.sleep(5)
        url = st.get("run_page_url")
        if st["state"].get("result_state") != "SUCCESS":
            raise DatabricksError(f"cuOpt job failed: {st['state'].get('state_message', '')[:300]} ({url})")
        out = _api(host, token, "GET", f"/api/2.1/jobs/runs/get-output?run_id={st['tasks'][0]['run_id']}")
        res = json.loads((out.get("notebook_output") or {}).get("result") or "{}")
        if res.get("error"):
            raise DatabricksError(f"cuOpt on Databricks: {res['error'][:300]} ({url})")
        stats = res.get("milp_stats") or {}
        return {
            "status": str(res.get("status") or ""), "objective": res.get("objective"), "values": res.get("values") or {},
            "solve_seconds": float(res.get("solve_s") or 0), "wall_seconds": round(time.perf_counter() - t_wall, 1),
            "gpu": (res.get("gpu") or "").split(",")[0], "url": url, "run_id": rid, "cuopt_version": res.get("cuopt_version"),
            "mip_gap": stats.get("mip_gap"), "bound": stats.get("solution_bound"), "accelerator": accel,
        }
    finally:
        try:  # the model file is only needed by this run
            _api(host, token, "POST", "/api/2.0/workspace/delete", {"path": f"{folder}/{name}"})
        except Exception:
            pass
