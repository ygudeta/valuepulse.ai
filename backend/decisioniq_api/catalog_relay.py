"""BigLake catalog relay for engines that can't talk to the BigLake Iceberg REST catalog directly.

BigLake needs two things some engines can't provide:
  * an `x-goog-user-project` header on every call. DuckDB 2.0 can only add headers through an HTTP secret, which then
    leaks into its GCS reads ("conflicts with HTTPFS-owned header"); Trino's OAUTH2 mode sends no extra headers.
  * a `bl://projects/P/catalogs/C` warehouse. Trino 484 refuses warehouse URIs with an unknown scheme when vended
    credentials are on ("Vended credentials do not support warehouse locations with the bl scheme").

So those engines point their catalog at /iceberg-relay/biglake/{project} with the plain warehouse
`projects/P/catalogs/C`; the relay adds the header, restores the bl:// scheme and forwards to BigLake. Only catalog
calls pass through (the engine's own bearer token included); table data is read straight from GCS with the vended
token. The upstream is fixed to BigLake, so the relay can't be pointed at anything else.
"""
from __future__ import annotations

import re
import urllib.error
import urllib.parse
import urllib.request

UPSTREAM = "https://biglake.googleapis.com/iceberg/v1/restcatalog"
_PROJECT = re.compile(r"^[a-z][a-z0-9-]{4,61}[a-z0-9]$")
_DROP = {"host", "content-length", "accept-encoding", "connection", "x-goog-user-project"}


def plain_warehouse(warehouse: str) -> str:
    """bl://projects/P/catalogs/C -> projects/P/catalogs/C (what engines send to the relay)."""
    return warehouse[len("bl://"):] if warehouse.startswith("bl://") else warehouse


def endpoint(base: str, project: str) -> str:
    return f"{base.rstrip('/')}/iceberg-relay/biglake/{project}"


def forward(project: str, path: str, query: str, method: str, headers: dict[str, str], body: bytes | None):
    """Blocking forward to BigLake; returns (status, content_type, body)."""
    if not _PROJECT.match(project):
        return 400, "application/json", b'{"error":{"code":400,"message":"invalid project id"}}'
    params = urllib.parse.parse_qsl(query, keep_blank_values=True)
    params = [(k, "bl://" + v if k == "warehouse" and v.startswith("projects/") else v) for k, v in params]
    hdr = {k: v for k, v in headers.items() if k.lower() not in _DROP}
    hdr["x-goog-user-project"] = project
    url = f"{UPSTREAM}/{path.lstrip('/')}" + (f"?{urllib.parse.urlencode(params)}" if params else "")
    req = urllib.request.Request(url, data=body or None, method=method, headers=hdr)
    try:
        with urllib.request.urlopen(req, timeout=120) as r:
            return r.status, r.headers.get("Content-Type", "application/json"), r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.headers.get("Content-Type", "application/json"), e.read()
