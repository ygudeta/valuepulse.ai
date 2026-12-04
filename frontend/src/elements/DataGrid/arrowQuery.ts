import { $V } from "@core/values";
import type { DataGrid } from "@elements/DataGrid/DataGrid";

/** DuckDB column type → the app's column type (icons, charts). */
const appType = (t: string) =>
    /INT|DECIMAL|DOUBLE|FLOAT|REAL|NUMERIC/i.test(t)
        ? "number"
        : /^DATE$/i.test(t)
          ? "date"
          : /TIMESTAMP/i.test(t)
            ? "datetime"
            : /BOOL/i.test(t)
              ? "boolean"
              : "string";

/** The first rows show as soon as this many have arrived; the rest are appended in larger groups. */
const FIRST_ROWS = 20_000,
    APPEND_ROWS = 100_000;

/**
 * Runs a query on a table's source and loads the Arrow result into DuckDB-WASM progressively: record batches are read
 * from the response as they arrive, the first rows become the grid at once (onProgress), the rest are appended while
 * you already scroll, sort and search. Resolves when the whole result is in, with the first rows as a plain table for
 * everything that reads results that way (charts, export, history).
 */
export const runArrowQuery = async (
    repositoryId: string,
    input: string,
    maxRows: number,
    table = "explorer_result",
    onProgress?: (grid: DataGrid) => void,
    /** a composable engine's key: run on that engine over the table's Iceberg REST catalog instead of the source */
    engine?: string,
) => {
    const t0 = performance.now();
    const res = await fetch(`${$V.api.endpoints.root}/repository/${encodeURIComponent(repositoryId)}/query/arrow`, {
        method: "POST",
        credentials: "include",
        headers: { "Content-Type": "application/json", Accept: "application/vnd.apache.arrow.stream" },
        body: JSON.stringify({ input, limit: maxRows, ...(engine ? { engine } : {}) }),
    });
    if (!res.ok || !res.body) {
        const body = await res.json().catch(() => null);
        throw Object.assign(new Error(body?.message ?? res.statusText), { code: res.status, response: body });
    }
    const capped = res.headers.get("X-VP-Capped") == "1",
        platform = res.headers.get("X-VP-Platform") || undefined,
        engineName = res.headers.get("X-VP-Engine") ? decodeURIComponent(res.headers.get("X-VP-Engine")!) : undefined,
        engineSql = res.headers.get("X-VP-Engine-Sql")
            ? new TextDecoder().decode(Uint8Array.from(atob(res.headers.get("X-VP-Engine-Sql")!), (ch) => ch.charCodeAt(0)))
            : undefined,
        // a cross-platform run: the catalogs the engine attached ("name:Platform,…") and whether the SQL ran as written
        catalogs = (res.headers.get("X-VP-Catalogs") || "")
            .split(",")
            .filter(Boolean)
            .map((c) => {
                const [name, platform] = c.split(":");
                return { name, platform: platform || "" };
            }),
        engineDialect = res.headers.get("X-VP-Dialect") || undefined;
    const [{ RecordBatchReader, Table, tableToIPC }, duck] = await Promise.all([
        import("apache-arrow"),
        import("@elements/DataGrid/duck"),
    ]);
    const c = await duck.conn();
    await c.query(`DROP TABLE IF EXISTS ${duck.ident(table)}`);

    let created = false,
        loaded = 0,
        pending: Array<any> = [],
        pendingRows = 0,
        bytes = 0,
        cols: Array<{ name: string; type: string }> = [];
    const grid = (loading: boolean): DataGrid => ({
        table,
        columns: cols,
        loaded,
        maxRows,
        capped: capped || loaded >= maxRows,
        elapsedMs: Math.round(performance.now() - t0),
        loading,
        run: t0,
        platform,
        engine: engineName,
        engineSql,
        catalogs: catalogs.length ? catalogs : undefined,
        engineDialect,
    });
    const flush = async () => {
        if (!pending.length) return;
        const ipc = tableToIPC(new Table(pending), "stream");
        bytes += ipc.byteLength;
        await c.insertArrowFromIPCStream(ipc, { name: table, create: !created });
        loaded += pendingRows;
        pending = [];
        pendingRows = 0;
        if (!created) {
            created = true;
            cols = await duck.columns(table);
        }
        onProgress?.(grid(true));
    };
    const reader = await RecordBatchReader.from(res.body as any);
    for await (const batch of reader as any) {
        pending.push(batch);
        pendingRows += batch.numRows;
        if (pendingRows >= (created ? APPEND_ROWS : FIRST_ROWS)) await flush();
    }
    await flush();
    if (!created) {
        // no rows: an empty table with the result's columns
        const schema = (reader as any).schema;
        await c.insertArrowFromIPCStream(tableToIPC(new Table(schema), "stream"), { name: table, create: true });
        cols = await duck.columns(table);
    }
    const first = await duck.rows(`SELECT * FROM ${duck.ident(table)} LIMIT 200`);
    const plain: VPTypeExplorer.ResultTable = {
        type: "table",
        columns: cols.map((col) => ({ name: col.name, type: appType(col.type) as VPTypeData.ColumnType })),
        rows: first.map((r) =>
            cols.map((col) => {
                const v = r[col.name];
                return typeof v == "bigint" ? Number(v) : v instanceof Date ? v.toISOString() : v;
            }),
        ),
        total: loaded,
    };
    return { grid: grid(false), plain, bytes };
};
