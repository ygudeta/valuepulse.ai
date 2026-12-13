# Governance graph sidecar

Optional. ValuePulse works as before when it is not installed or not running.

```bash
scripts/graph-sidecar/graph.sh checksum   # once per platform: compare with the release page, add to checksums.sha256
scripts/graph-sidecar/graph.sh setup
scripts/graph-sidecar/graph.sh start      # localhost only
```

With it up, ValuePulse syncs metadata (never row or sample values) into one named graph per product and per
dashboard or report: a full build first, then only changed graphs every 20 seconds
(`VALUEPULSE_GRAPH_SYNC_SECONDS`). Admins can rebuild with `POST /governance-graph/rebuild`.

Demo metadata for a local development slot: `POST /governance-graph/demo-seed` (remove: `?remove=true`).

## Licence

| Component | Version | Licence | Use |
|---|---|---|---|
| Oxigraph server | 0.4.11 | MIT or Apache-2.0 | downloaded binary, not committed |
| RocksDB (bundled in Oxigraph) | as bundled | dual GPLv2 or Apache-2.0; ValuePulse uses it under **Apache-2.0** | storage engine inside the binary |

No AGPL or GPL-only component is added. These entries come from the projects' published licences as known when
written; they have **not** been re-checked against the downloaded release, which must be done when the checksum is
pinned (including the licences of the other libraries compiled into the binary).

Reasoning is done by ValuePulse's own rule engine (`Services/GovernanceGraph/GovernanceModel.cs`), with dotNetRDF
(MIT), which the backend already used.
