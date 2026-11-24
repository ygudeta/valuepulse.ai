# Databricks notebook source
# MAGIC %md
# MAGIC ## ValuePulse DecisionIQ · NVIDIA cuOpt on serverless GPU
# MAGIC Solves a model exported by DecisionIQ (MPS) with cuOpt and returns the solution as JSON.

# COMMAND ----------
# MAGIC %pip install --quiet --extra-index-url=https://pypi.nvidia.com "cuopt-cu12" "nvidia-nccl-cu12"

# COMMAND ----------
dbutils.library.restartPython()

# COMMAND ----------
import json, time, subprocess, traceback, os
dbutils.widgets.text("mps_path", "")
dbutils.widgets.text("time_limit", "30")
dbutils.widgets.text("gap", "0.01")
mps = dbutils.widgets.get("mps_path"); tl = float(dbutils.widgets.get("time_limit")); gap = float(dbutils.widgets.get("gap"))
out = {"mps": mps}
try:
    out["gpu"] = subprocess.run(["nvidia-smi", "--query-gpu=name,memory.total,driver_version", "--format=csv,noheader"], capture_output=True, text=True).stdout.strip()
except Exception as e:
    out["gpu"] = f"nvidia-smi failed: {e}"
# the compiled solver ships in the libcuopt wheel: load it (and its folder) before importing the Python API
import glob, ctypes, site, importlib.metadata as md
out["packages"] = {d.metadata["Name"]: d.version for d in md.distributions() if "cuopt" in (d.metadata["Name"] or "").lower() or "rmm" in (d.metadata["Name"] or "").lower() or "rapids" in (d.metadata["Name"] or "").lower()}
roots = site.getsitepackages() + [site.getusersitepackages()]
# dependency order: CUDA runtime libraries (NCCL, cuBLAS, cuSPARSE, …), RMM, then cuOpt's math library and the rest
cuda_libs = sorted({p for d in roots for p in glob.glob(f"{d}/nvidia/*/lib/lib*.so*")})
rmm_libs = sorted({p for d in roots for p in glob.glob(f"{d}/librmm/lib64/*.so*") + glob.glob(f"{d}/rapids_logger/lib64/*.so*")})
cuopt_libs = sorted({p for d in roots for p in glob.glob(f"{d}/libcuopt*/lib64/libcuopt*.so*")}, key=lambda p: (0 if "mathopt" in p else 1, p))
# NCCL: wherever pip or the image put it
nccl = subprocess.run("find / -xdev \\( -path /proc -o -path /sys \\) -prune -o -name 'libnccl.so*' -print 2>/dev/null | head -5", shell=True, capture_output=True, text=True, timeout=120).stdout.split()
out["nccl_found"] = nccl
try: out["nccl_pkg"] = md.version("nvidia-nccl-cu12")
except Exception as e: out["nccl_pkg"] = f"not installed ({type(e).__name__})"
cuda_libs = nccl + [p for p in cuda_libs if "nccl" not in p.split("/")[-1] or p in nccl]
libs = cuda_libs + rmm_libs + cuopt_libs
out["libs"] = [p.split("site-packages/")[-1] for p in cuopt_libs]
out["cuda_libs"] = len(cuda_libs)
try:
    import libcuopt
    if hasattr(libcuopt, "load_library"): libcuopt.load_library()
except Exception as e:
    out["libcuopt_load"] = str(e)[:200]
for p in libs:
    try: ctypes.CDLL(p, mode=ctypes.RTLD_GLOBAL)
    except Exception as e: out.setdefault("preload_errors", []).append(f"{p.split('/')[-1]}: {str(e).split('site-packages/')[-1][:160]}")
try:
    import cuopt
    out["cuopt_version"] = getattr(cuopt, "__version__", "?")
    from cuopt import linear_programming as lp
    import importlib, pkgutil, shutil
    # where this cuOpt release keeps its MPS reader (it moved between releases)
    found = [m.name for m in pkgutil.walk_packages(__import__("cuopt").__path__, "cuopt.") if "mps" in m.name.lower() or "io" in m.name.lower().split(".")[-1]]
    reader = None
    for mod, fn in [("cuopt_mps_parser", "ParseMps"), ("cuopt.linear_programming", "ParseMps"), ("cuopt.linear_programming", "read_mps"),
                    ("cuopt.mps_parser", "ParseMps")] + [(m, "ParseMps") for m in found]:
        try:
            reader = getattr(importlib.import_module(mod), fn); out["mps_reader"] = f"{mod}.{fn}"; break
        except Exception:
            continue
    if reader is None:
        raise RuntimeError("no MPS reader in this cuOpt build")
    t0 = time.perf_counter()
    dm = reader(mps)
    out["parse_s"] = round(time.perf_counter() - t0, 3)
    settings = lp.SolverSettings()
    for k, v in (("time_limit", tl), ("mip_relative_gap", gap)):
        try:
            settings.set_parameter(k, v)
        except Exception as e:
            out.setdefault("settings_warnings", []).append(f"{k}: {e}")
    t0 = time.perf_counter()
    sol = lp.Solve(dm, settings)
    out["solve_s"] = round(time.perf_counter() - t0, 3)
    def get(name, *a):
        f = getattr(sol, name, None)
        try:
            return f(*a) if callable(f) else f
        except Exception as e:
            return f"error: {e}"
    out["status"] = str(get("get_termination_reason") or get("get_termination_status"))
    out["objective"] = get("get_primal_objective")
    stats = get("get_milp_stats")
    if isinstance(stats, dict):
        out["milp_stats"] = {k: (v if isinstance(v, (int, float, str)) else str(v)) for k, v in stats.items()}
    names = list(dm.get_variable_names()) if hasattr(dm, "get_variable_names") else []
    prim = get("get_primal_solution")
    values = [float(v) for v in (prim.tolist() if hasattr(prim, "tolist") else (prim if isinstance(prim, (list, tuple)) else []))]
    out["variables"] = len(values)
    out["values"] = {n: v for n, v in zip(names, values) if abs(v) > 1e-9}
except Exception as e:
    out["error"] = f"{type(e).__name__}: {e}"
    out["trace"] = traceback.format_exc()[-1500:]
dbutils.notebook.exit(json.dumps(out, default=str))
