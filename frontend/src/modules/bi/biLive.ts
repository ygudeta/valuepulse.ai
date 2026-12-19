import { $V } from "@core/values";
import { toFilterBody } from "@modules/bi/BIWidgetsFilter";

/**
 * PulseBI's live data path (Explorer's): each widget's SQL runs in the source database with the board's filters
 * applied there (pushdown), streams back as Apache Arrow, lands in DuckDB-WASM, and the widget redraws on the canvas
 * from it. The board no longer comes back as one JSON document per filter change; widgets load in parallel and each
 * one shows as soon as its rows arrive.
 *
 * Charts are rebuilt in the browser from `view.dataset` (the same build the board already uses), KPIs take the first
 * value, tables take the rows. Maps keep the server's data for now (their view is built from geography on the server).
 */

export type LiveStats = { ms: number; rows: number; bytes: number; at: number };

const num = (v: unknown) => (typeof v == "bigint" ? Number(v) : v);
/** a DuckDB value as the widget expects it (dates as ISO text, big integers as numbers) */
const plain = (v: unknown): unknown =>
    v == null
        ? null
        : typeof v == "bigint"
          ? Number(v)
          : v instanceof Date
            ? v.toISOString().slice(0, 10)
            : typeof v == "object"
              ? JSON.stringify(v)
              : v;
const key = (s: unknown) =>
    String(s ?? "")
        .toLowerCase()
        .replace(/[^a-z0-9]/g, "");

/** Which widgets can be redrawn from their rows in the browser. */
export const isLive = (w: any) =>
    !!w?.id &&
    !!(w.query || w.queryTemplate) &&
    (w.type == "map" ||
        (w.type == "kpi" && w.option) ||
        w.type == "table" ||
        !!w.view?.dataset?.dimensions?.length ||
        Array.isArray(w.view?.tree));

/** Live tables that have no rows yet (a saved board keeps the query, not the rows): the editor fetches these. */
export const tablesToFill = (widgets?: Array<any>) =>
    (widgets ?? []).filter((w) => w?.type == "table" && isLive(w) && !w.option?.rows?.length);

/**
 * The editor's fetched table rows are transient: they were read under the editor's own access and would go stale, so a
 * save must never store them (each viewer streams their own rows). The widget remembers the option it was saved with
 * and the option the fetch put in its place; while that fetched option is still the widget's, the stored one is used.
 */
export const fillTables = async (boardId: string, widgets: Array<any>, load = loadBoard) => {
    const before = new Map(widgets.map((w) => [w, w.option]));
    await load({ id: boardId, widgets }, {});
    for (const [w, saved] of before)
        if (w.option !== saved) w._temp = { ...(w._temp ?? {}), filled: { option: w.option, saved } };
};

/** The option a save sends: the stored one while the widget still shows rows the editor fetched, else its own. */
export const storedOption = (w: any) => {
    const filled = w?._temp?.filled;
    return filled && filled.option === w.option ? filled.saved : w?.option;
};

/** On a widget's save copy: put back the stored option in place of rows the editor fetched (a copy, never shared). */
export const stripFetchedRows = (widget: any, cloned: any) => {
    const stored = storedOption(widget);
    if (stored !== widget?.option) cloned.option = stored === undefined ? undefined : JSON.parse(JSON.stringify(stored));
    return cloned;
};

/** Rows into the widget: the chart's dataset (columns matched by name, else by position), the KPI value, the table. */
const apply = (w: any, cols: Array<string>, rows: Array<Array<unknown>>) => {
    if (w.type == "kpi") {
        const first = rows[0] ?? [];
        const i = Math.max(
            0,
            first.findIndex((v) => typeof v == "number"),
        );
        if (first.length) w.option = { ...w.option, value: String(first[i] ?? "") };
        return;
    }
    if (w.type == "table") {
        w.option = { ...(w.option ?? {}), columns: cols, rows };
        return;
    }
    if (Array.isArray(w.view?.tree)) {
        // treemap / sunburst: the text columns are the levels, the number is the size
        const valueCol = cols.findIndex((_, i) => rows.length > 0 && rows.every((r) => typeof r[i] == "number"));
        const levels = cols.map((_, i) => i).filter((i) => i != valueCol);
        const root: Array<any> = [];
        for (const r of rows) {
            let nodes = root;
            levels.forEach((li, depth) => {
                const name = String(r[li] ?? "");
                let node = nodes.find((n) => n.name == name);
                if (!node) nodes.push((node = { name, value: 0, children: [] }));
                node.value += Number(r[valueCol] ?? 0) || 0;
                if (depth < levels.length - 1) nodes = node.children;
            });
        }
        w.view = { ...w.view, tree: root };
        return;
    }
    const ds = w.view?.dataset;
    if (!ds?.dimensions) return;
    const want = ds.dimensions.map((d: any) => d.name);
    const byName = want.map((n: string) => cols.findIndex((c) => key(c) == key(n)));
    const order = byName.every((i: number) => i >= 0) ? byName : want.map((_: string, i: number) => i);
    w.view = { ...w.view, dataset: { ...ds, source: rows.map((r) => order.map((i: number) => r[i])) } };
};

/**
 * One widget's rows: fetched as Arrow, loaded into DuckDB-WASM (table bi_<widget>), read back and applied.
 * Resolves to timing stats, or null when the widget keeps its server data (no query, a platform that doesn't stream).
 */
export const loadWidget = async (boardId: string, w: any, filters: Record<string, any>): Promise<LiveStats | null> => {
    const t0 = performance.now();
    if (w.type == "map") return loadServerWidget(boardId, w, filters, t0);
    const res = await fetch(
        `${$V.api.endpoints.root}/bi/${encodeURIComponent(boardId)}/widgets/${encodeURIComponent(w.id)}/arrow`,
        {
            method: "POST",
            credentials: "include",
            headers: { "Content-Type": "application/json", Accept: "application/vnd.apache.arrow.stream" },
            body: JSON.stringify({ filters: toFilterBody(filters) }),
        },
    );
    if (res.status != 200) return null;
    const bytes = new Uint8Array(await res.arrayBuffer());
    // DuckDB's worker takes the buffer (transferred): its size is read first
    const size = bytes.length;
    const duck = await import("@elements/DataGrid/duck");
    const table = `bi_${String(w.id).replace(/\W/g, "_")}`;
    await duck.loadArrow(table, bytes);
    const described = await duck.columns(table);
    const cols = described.map((c) => c.name);
    // DuckDB hands dates and timestamps back as epoch milliseconds: back to ISO text, as the board's saved data has them
    const isDate = described.map((c) => /^(DATE|TIMESTAMP)/i.test(c.type));
    const isTimestamp = described.map((c) => /^TIMESTAMP/i.test(c.type));
    // DECIMAL and HUGEINT come back from DuckDB-WASM as objects, not numbers: read them as DOUBLE
    const select = described
        .map((c) =>
            /^(DECIMAL|HUGEINT|UHUGEINT)/i.test(c.type)
                ? `CAST(${duck.ident(c.name)} AS DOUBLE) AS ${duck.ident(c.name)}`
                : duck.ident(c.name),
        )
        .join(", ");
    const objs = await duck.rows(`SELECT ${select} FROM ${duck.ident(table)}`);
    const rows = objs.map((o) =>
        cols.map((c, i) => {
            const v = num(o[c]);
            if (isDate[i] && typeof v == "number") {
                const iso = new Date(v).toISOString();
                return isTimestamp[i] && !iso.endsWith("T00:00:00.000Z")
                    ? iso.slice(0, 19).replace("T", " ")
                    : iso.slice(0, 10);
            }
            return plain(v);
        }),
    );
    apply(w, cols, rows);
    w._temp = { ...(w._temp ?? {}), live: { table, columns: cols } };
    return { ms: Math.round(performance.now() - t0), rows: rows.length, bytes: size, at: Date.now() };
};

/** Maps: their geography (regions, points, flows) is built on the server, so the one widget comes back whole with the
 * filters applied (the rest of the board isn't re-run). */
const loadServerWidget = async (
    boardId: string,
    w: any,
    filters: Record<string, any>,
    t0: number,
): Promise<LiveStats | null> => {
    const res = await fetch(
        `${$V.api.endpoints.root}/bi/${encodeURIComponent(boardId)}/widgets/${encodeURIComponent(w.id)}/view`,
        {
            method: "POST",
            credentials: "include",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ filters: toFilterBody(filters) }),
        },
    );
    if (!res.ok) return null;
    const text = await res.text();
    const fresh = JSON.parse(text)?.data;
    if (!fresh) return null;
    // the measures keep the names the board shows (the refresh returns the query's column names)
    const named = (w.option?.measures ?? []) as Array<any>;
    w.option = fresh.option ?? w.option;
    if (named.length && w.option?.measures?.length == named.length)
        w.option.measures = w.option.measures.map((m: any, i: number) => ({ ...m, name: named[i]?.name ?? m.name }));
    if (fresh.view) w.view = fresh.view;
    const marks = (w.option?.static?.length ?? 0) + (w.option?.regions?.length ?? 0) + (w.option?.flows?.length ?? 0);
    return { ms: Math.round(performance.now() - t0), rows: marks, bytes: text.length, at: Date.now() };
};

/**
 * Every live widget of a board, in parallel. `onWidget` is called as each one lands (the grid redraws it at once).
 * Resolves to totals; widgets that fail keep what they had.
 */
export const loadBoard = async (
    board: any,
    filters: Record<string, any>,
    onWidget?: (w: any, stats: LiveStats) => void,
    /** Filters left out of one widget's query (the widget a mark was clicked in stays unfiltered by its own selection). */
    skip?: (w: any) => Array<string>,
): Promise<{ widgets: number; live: number; ms: number; rows: number; bytes: number }> => {
    const t0 = performance.now();
    const widgets = (board?.widgets ?? []).filter(isLive);
    let live = 0,
        rows = 0,
        bytes = 0;
    await Promise.all(
        widgets.map(async (w: any) => {
            const left = skip?.(w) ?? [],
                own = left.length ? Object.fromEntries(Object.entries(filters).filter(([id]) => !left.includes(id))) : filters;
            const s = await loadWidget(board.id ?? board._key, w, own).catch(() => null);
            if (!s) return;
            live++;
            rows += s.rows;
            bytes += s.bytes;
            onWidget?.(w, s);
        }),
    );
    return { widgets: widgets.length, live, ms: Math.round(performance.now() - t0), rows, bytes };
};
