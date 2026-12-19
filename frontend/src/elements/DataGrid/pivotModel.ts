/**
 * Pivot tables for the Explorer results: the layout (saved with the query), the SQL that computes it (DuckDB SQL, run
 * in the browser on the loaded rows or translated to the source's dialect on all rows), and the assembly of the rows
 * that come back into a nested table with subtotals and grand totals.
 *
 * Every total (subtotal, row, column, grand) is its own grouping set computed from the raw rows, never a sum of the
 * cells on screen, so distinct counts, averages, minimums and maximums are right.
 */
export type PivotAgg = "sum" | "count" | "countDistinct" | "avg" | "min" | "max";
export type DateBy = "year" | "quarter" | "month";
export interface PivotField {
    name: string;
    /** a date field grouped by part of the date */
    by?: DateBy;
}
/** field "" is the row count (count of rows) */
export interface PivotValue {
    field: string;
    agg: PivotAgg;
}
export interface PivotLayout {
    v: 1;
    rows: Array<PivotField>;
    cols: Array<PivotField>;
    values: Array<PivotValue>;
    /** sort sibling groups by one value in one column (colId from colIdOf; "[]" is the grand total column) */
    sort?: { colId: string; vi: number; dir: "ASC" | "DESC" };
    /** collapsed row groups (rowIdOf) */
    collapsed: Array<string>;
    /** keep the N most frequent values of a column field and group the rest as "Other" */
    top?: { field: string; n: number };
    /** only these values of a field are pivoted (null = the blank group) */
    filters?: Record<string, Array<string | null>>;
}
export interface PivotColumn {
    name: string;
    type: string;
}
export type PivotRow = Record<string, unknown>;

/** the most distinct column combinations a pivot shows; more is a message with fixes, never a silent cut */
export const PIVOT_CAP = 200;
/** the most result rows (groups) one pivot reads */
export const PIVOT_LIMIT = 100_000;
export const AGGS: Array<PivotAgg> = ["sum", "count", "countDistinct", "avg", "min", "max"];
export const OTHER = "Other";

const qi = (n: string) => `"${n.replace(/"/g, '""')}"`;
const sqlStr = (s: string) => `'${s.replace(/'/g, "''")}'`;
const isNumType = (t: string) =>
    /^(TINYINT|SMALLINT|INTEGER|BIGINT|HUGEINT|UTINYINT|USMALLINT|UINTEGER|UBIGINT|FLOAT|DOUBLE|REAL|DECIMAL|NUMERIC)/i.test(t);
export const isDateType = (t: string) => /^(DATE|TIMESTAMP)/i.test(t);

export const emptyLayout = (): PivotLayout => ({ v: 1, rows: [], cols: [], values: [], collapsed: [] });
export const hasValues = (l: PivotLayout) => l.values.length > 0;

/** which aggregates a column can take (sum and average need numbers) */
export const aggsFor = (type: string): Array<PivotAgg> =>
    isNumType(type) ? AGGS : AGGS.filter((a) => a != "sum" && a != "avg");

/** a layout kept to the columns of this result; says what was dropped */
export const fitLayout = (l: PivotLayout, columns: Array<PivotColumn>): { layout: PivotLayout; dropped: Array<string> } => {
    const dropped: Array<string> = [];
    const type = (n: string) => columns.find((c) => c.name == n)?.type;
    const keepDim = (f: PivotField) => {
        const t = type(f.name);
        if (t === undefined) return (dropped.push(f.name), false);
        if (f.by && !isDateType(t)) delete f.by;
        return true;
    };
    const out: PivotLayout = {
        ...emptyLayout(),
        ...l,
        rows: (l.rows ?? []).map((f) => ({ ...f })).filter(keepDim),
        cols: (l.cols ?? []).map((f) => ({ ...f })).filter(keepDim),
        values: (l.values ?? []).filter((v) => {
            if (v.field === "") return true;
            const t = type(v.field);
            if (t === undefined) return (dropped.push(v.field), false);
            if (!aggsFor(t).includes(v.agg)) v.agg = "count";
            return true;
        }),
        collapsed: l.collapsed ?? [],
    };
    if (out.top && !out.cols.some((c) => c.name == out.top!.field)) delete out.top;
    if (out.filters)
        out.filters = Object.fromEntries(Object.entries(out.filters).filter(([f]) => type(f) !== undefined));
    if (out.sort && out.sort.vi >= out.values.length) delete out.sort;
    return { layout: out, dropped };
};

// ------------------------------------------------------------------------------------------------ SQL

/** a dimension as an expression over the source column (dates grouped by part; portable across dialects) */
export const dimExpr = (f: PivotField, top?: Array<string>, isTop = false): string => {
    const c = qi(f.name);
    const part = (p: string) => `CAST(EXTRACT(${p} FROM ${c}) AS INTEGER)`;
    const base =
        f.by == "year"
            ? part("YEAR")
            : f.by == "quarter"
              ? `(${part("YEAR")} * 10 + ${part("QUARTER")})`
              : f.by == "month"
                ? `(${part("YEAR")} * 100 + ${part("MONTH")})`
                : c;
    if (!isTop || !top) return base;
    return `CASE WHEN ${base} IS NULL THEN NULL WHEN CAST(${base} AS VARCHAR) IN (${top.map(sqlStr).join(", ") || "''"}) THEN CAST(${base} AS VARCHAR) ELSE ${sqlStr(OTHER)} END`;
};

const whereOf = (l: PivotLayout) => {
    const parts = Object.entries(l.filters ?? {})
        .filter(([, vals]) => vals.length)
        .map(([field, vals]) => {
            const real = vals.filter((v): v is string => v !== null);
            const ors = [];
            if (real.length) ors.push(`CAST(${qi(field)} AS VARCHAR) IN (${real.map(sqlStr).join(", ")})`);
            if (vals.includes(null)) ors.push(`${qi(field)} IS NULL`);
            return `(${ors.join(" OR ")})`;
        });
    return parts.length ? ` WHERE ${parts.join(" AND ")}` : "";
};

const measureFields = (l: PivotLayout) => [...new Set(l.values.map((v) => v.field).filter((f) => f !== ""))];

/** the inner select: every dimension and measure column under a fixed alias */
const innerSql = (l: PivotLayout, src: string, top?: Array<string>) => {
    const isTop = (f: PivotField) => l.top?.field == f.name;
    const list = [
        ...l.rows.map((f, i) => `${dimExpr(f, top, isTop(f))} AS ${qi(`__r${i}`)}`),
        ...l.cols.map((f, j) => `${dimExpr(f, top, isTop(f))} AS ${qi(`__c${j}`)}`),
        ...measureFields(l).map((f, k) => `${qi(f)} AS ${qi(`__m${k}`)}`),
    ];
    if (!list.length) list.push("1 AS __one");
    return `SELECT ${list.join(", ")} FROM ${src} AS s${whereOf(l)}`;
};

/** the pivot query: one grouping set per (row depth, column depth), so every subtotal and total is computed from raw rows */
export const pivotSql = (l: PivotLayout, columns: Array<PivotColumn>, src: string, top?: Array<string>): string => {
    const n = l.rows.length,
        m = l.cols.length;
    const type = (f: string) => columns.find((c) => c.name == f)?.type ?? "";
    const fields = measureFields(l);
    const agg = (v: PivotValue, i: number) => {
        if (v.field === "") return `count(*) AS ${qi(`__v${i}`)}`;
        const c = qi(`__m${fields.indexOf(v.field)}`);
        const t = type(v.field);
        const num = (e: string) => (isNumType(t) ? `CAST(${e} AS DOUBLE)` : `CAST(${e} AS VARCHAR)`);
        const e =
            v.agg == "sum"
                ? `CAST(sum(${c}) AS DOUBLE)`
                : v.agg == "avg"
                  ? `CAST(avg(${c}) AS DOUBLE)`
                  : v.agg == "count"
                    ? `count(${c})`
                    : v.agg == "countDistinct"
                      ? `count(DISTINCT ${c})`
                      : num(`${v.agg}(${c})`);
        return `${e} AS ${qi(`__v${i}`)}`;
    };
    const select = [
        ...l.rows.flatMap((_, i) => [
            qi(`__r${i}`),
            `CAST(${qi(`__r${i}`)} AS VARCHAR) AS ${qi(`__rt${i}`)}`,
            `GROUPING(${qi(`__r${i}`)}) AS ${qi(`__rg${i}`)}`,
        ]),
        ...l.cols.flatMap((_, j) => [
            qi(`__c${j}`),
            `CAST(${qi(`__c${j}`)} AS VARCHAR) AS ${qi(`__ct${j}`)}`,
            `GROUPING(${qi(`__c${j}`)}) AS ${qi(`__cg${j}`)}`,
        ]),
        ...l.values.map(agg),
    ];
    const sets: Array<string> = [];
    for (let d = 0; d <= n; d++)
        for (let e = 0; e <= m; e++)
            sets.push(
                `(${[
                    ...l.rows.slice(0, d).map((_, i) => qi(`__r${i}`)),
                    ...l.cols.slice(0, e).map((_, j) => qi(`__c${j}`)),
                ].join(", ")})`,
            );
    return `SELECT ${select.join(", ")} FROM (${innerSql(l, src, top)}) AS t GROUP BY GROUPING SETS (${sets.join(", ")}) LIMIT ${PIVOT_LIMIT}`;
};

/** how many distinct column combinations the pivot would have */
export const cardinalitySql = (l: PivotLayout, src: string, top?: Array<string>) => {
    const isTop = (f: PivotField) => l.top?.field == f.name;
    return `SELECT count(*) AS n FROM (SELECT DISTINCT ${l.cols.map((f, j) => `${dimExpr(f, top, isTop(f))} AS ${qi(`__c${j}`)}`).join(", ")} FROM ${src} AS s${whereOf(l)}) AS t`;
};
/** the distinct values of each column field (to say which field is the wide one) */
export const distinctSql = (l: PivotLayout, src: string) =>
    `SELECT ${l.cols.map((f, j) => `count(DISTINCT ${dimExpr(f)}) AS ${qi(`__d${j}`)}`).join(", ")} FROM ${src} AS s${whereOf(l)}`;
/** the N most frequent values of a field */
export const topSql = (l: PivotLayout, f: PivotField, n: number, src: string) =>
    `SELECT CAST(${dimExpr(f)} AS VARCHAR) AS v, count(*) AS c FROM ${src} AS s${whereOf(l)} GROUP BY 1 ORDER BY c DESC, v ASC LIMIT ${n}`;
/** the values of a field (a filter picks among them) */
export const valuesSql = (_l: PivotLayout, f: string, src: string) =>
    `SELECT CAST(${qi(f)} AS VARCHAR) AS v, count(*) AS c FROM ${src} AS s GROUP BY 1 ORDER BY c DESC, v ASC LIMIT 200`;

/** the rows behind a cell: the source rows of its row group and column group that its value counted */
export const drillWhere = (
    l: PivotLayout,
    rowTexts: Array<string | null>,
    colTexts: Array<string | null>,
    vi: number,
    top?: Array<string>,
): string => {
    const isTop = (f: PivotField) => l.top?.field == f.name;
    const eq = (f: PivotField, t: string | null) => {
        const e = dimExpr(f, top, isTop(f));
        return t === null ? `${e} IS NULL` : `CAST(${e} AS VARCHAR) = ${sqlStr(t)}`;
    };
    const parts = [
        ...rowTexts.map((t, i) => eq(l.rows[i]!, t)),
        ...colTexts.map((t, j) => eq(l.cols[j]!, t)),
    ];
    const v = l.values[vi];
    if (v && v.field !== "") parts.push(`${qi(v.field)} IS NOT NULL`);
    for (const [field, vals] of Object.entries(l.filters ?? {})) {
        if (!vals.length) continue;
        const real = vals.filter((x): x is string => x !== null);
        const ors = [];
        if (real.length) ors.push(`CAST(${qi(field)} AS VARCHAR) IN (${real.map(sqlStr).join(", ")})`);
        if (vals.includes(null)) ors.push(`${qi(field)} IS NULL`);
        parts.push(`(${ors.join(" OR ")})`);
    }
    return parts.length ? ` WHERE ${parts.join(" AND ")}` : "";
};

// ------------------------------------------------------------------------------------------------ assembly

export type Cell = number | string | null;
export const rowIdOf = (texts: Array<string | null>) => JSON.stringify(texts);
export const colIdOf = rowIdOf;
export interface Node {
    id: string;
    depth: number;
    texts: Array<string | null>;
    raw: Array<unknown>;
    parent: string;
}
export interface PivotModel {
    rowNodes: Map<string, Node>;
    colNodes: Map<string, Node>;
    cells: Map<string, Array<Cell>>;
    rowCount: number;
}
const num = (v: unknown): Cell =>
    v === null || v === undefined ? null : typeof v == "bigint" ? Number(v) : typeof v == "number" || typeof v == "string" ? v : String(v);

/** reads the result rows of pivotSql into nodes and cells */
export const assemble = (l: PivotLayout, data: Array<PivotRow>): PivotModel => {
    const n = l.rows.length,
        m = l.cols.length;
    const model: PivotModel = { rowNodes: new Map(), colNodes: new Map(), cells: new Map(), rowCount: data.length };
    const depthOf = (row: PivotRow, k: string, count: number) => {
        let d = 0;
        for (let i = 0; i < count; i++) if (Number(row[`__${k}g${i}`]) == 0) d++;
        return d;
    };
    for (const row of data) {
        const rd = depthOf(row, "r", n),
            cd = depthOf(row, "c", m);
        const rt = Array.from({ length: rd }, (_, i) => (row[`__rt${i}`] as string | null) ?? null);
        const ct = Array.from({ length: cd }, (_, j) => (row[`__ct${j}`] as string | null) ?? null);
        const rid = rowIdOf(rt),
            cid = colIdOf(ct);
        if (rd > 0 && !model.rowNodes.has(rid))
            model.rowNodes.set(rid, {
                id: rid,
                depth: rd,
                texts: rt,
                raw: Array.from({ length: rd }, (_, i) => row[`__r${i}`]),
                parent: rowIdOf(rt.slice(0, rd - 1)),
            });
        if (cd > 0 && !model.colNodes.has(cid))
            model.colNodes.set(cid, {
                id: cid,
                depth: cd,
                texts: ct,
                raw: Array.from({ length: cd }, (_, j) => row[`__c${j}`]),
                parent: colIdOf(ct.slice(0, cd - 1)),
            });
        model.cells.set(
            `${rid}|${cid}`,
            l.values.map((_, i) => num(row[`__v${i}`])),
        );
    }
    return model;
};

/** blank last, numbers by value, text by natural order */
export const compareRaw = (a: unknown, b: unknown): number => {
    if (a === null || a === undefined) return b === null || b === undefined ? 0 : 1;
    if (b === null || b === undefined) return -1;
    if (typeof a == "number" && typeof b == "number") return a - b;
    if (typeof a == "bigint" && typeof b == "bigint") return a < b ? -1 : a > b ? 1 : 0;
    return String(a).localeCompare(String(b), undefined, { numeric: true });
};

const childrenOf = (nodes: Map<string, Node>, parent: string) => [...nodes.values()].filter((x) => x.parent == parent);

export interface Labels {
    blank: string;
    grand: string;
    subtotal: string;
    rowsCount: string;
    aggs: Record<PivotAgg, string>;
    of: string;
    quarter: string;
}
/** a group value as people read it (dates by part, the blank group) */
export const fmtDim = (f: PivotField | undefined, text: string | null, L: Labels): string => {
    if (text === null) return L.blank;
    if (f?.by == "quarter" && /^\d{5,}$/.test(text)) return `${text.slice(0, -1)} ${L.quarter}${text.slice(-1)}`;
    if (f?.by == "month" && /^\d{5,}$/.test(text)) return `${text.slice(0, -2)}-${text.slice(-2)}`;
    return text;
};
export const valueLabel = (v: PivotValue, L: Labels) => (v.field === "" ? L.rowsCount : `${L.aggs[v.agg]} ${L.of} ${v.field}`);

export interface ColItem {
    id: string;
    kind: "leaf" | "sub" | "grand" | "values";
    label: string;
    texts: Array<string | null>;
}
/** the column groups in order: each leaf, a subtotal after each outer group, then the grand total */
export const colItems = (l: PivotLayout, model: PivotModel, L: Labels): Array<ColItem> => {
    const m = l.cols.length;
    if (!m) return [{ id: colIdOf([]), kind: "values", label: "", texts: [] }];
    const out: Array<ColItem> = [];
    const walk = (parent: string) => {
        const kids = childrenOf(model.colNodes, parent).sort((a, b) => compareRaw(a.raw[a.depth - 1], b.raw[b.depth - 1]));
        for (const k of kids) {
            const label = k.texts.map((t, i) => fmtDim(l.cols[i], t, L)).join(" / ");
            if (k.depth == m) out.push({ id: k.id, kind: "leaf", label, texts: k.texts });
            else {
                walk(k.id);
                out.push({ id: k.id, kind: "sub", label: `${L.subtotal} ${label}`, texts: k.texts });
            }
        }
    };
    walk(colIdOf([]));
    out.push({ id: colIdOf([]), kind: "grand", label: L.grand, texts: [] });
    return out;
};

export interface RowItem {
    id: string;
    depth: number;
    kind: "group" | "leaf" | "grand";
    label: string;
    texts: Array<string | null>;
    collapsed: boolean;
}
/** the rows to show, in order: groups with their children under them (unless collapsed), then the grand total */
export const rowItems = (l: PivotLayout, model: PivotModel, L: Labels): Array<RowItem> => {
    const n = l.rows.length;
    const out: Array<RowItem> = [];
    const collapsed = new Set(l.collapsed);
    const value = (rid: string) => {
        const s = l.sort;
        if (!s) return null;
        const c = model.cells.get(`${rid}|${s.colId}`)?.[s.vi];
        return c === undefined ? null : c;
    };
    const walk = (parent: string) => {
        const kids = childrenOf(model.rowNodes, parent);
        kids.sort((a, b) => {
            if (l.sort) {
                const x = value(a.id),
                    y = value(b.id);
                if (x === null || y === null) return x === y ? 0 : x === null ? 1 : -1;
                const d = compareRaw(x, y);
                if (d) return l.sort.dir == "ASC" ? d : -d;
            }
            return compareRaw(a.raw[a.depth - 1], b.raw[b.depth - 1]);
        });
        for (const k of kids) {
            const isGroup = k.depth < n;
            const label = fmtDim(l.rows[k.depth - 1], k.texts[k.depth - 1] ?? null, L);
            out.push({ id: k.id, depth: k.depth, kind: isGroup ? "group" : "leaf", label, texts: k.texts, collapsed: collapsed.has(k.id) });
            if (isGroup && !collapsed.has(k.id)) walk(k.id);
        }
    };
    if (n) walk(rowIdOf([]));
    out.push({ id: rowIdOf([]), depth: 0, kind: "grand", label: L.grand, texts: [], collapsed: false });
    return out;
};

/** the displayed table as a grid of values (what XLSX export writes), with each row's style hints */
export interface MatrixRow {
    cells: Array<Cell>;
    bold: boolean;
    indent: number;
}
export const matrix = (l: PivotLayout, model: PivotModel, L: Labels): { header: Array<Array<string>>; body: Array<MatrixRow> } => {
    const cols = colItems(l, model, L);
    const rows = rowItems(l, model, L);
    const k = l.values.length;
    const corner = l.rows.map((f) => f.name).join(" / ");
    const header: Array<Array<string>> = [];
    const valueNames = l.values.map((v) => valueLabel(v, L));
    if (l.cols.length && k > 1) {
        header.push([l.cols.map((f) => f.name).join(" / "), ...cols.flatMap((c) => Array.from({ length: k }, (_, i) => (i == 0 ? c.label : "")))]);
        header.push([corner, ...cols.flatMap(() => valueNames)]);
    } else if (l.cols.length) header.push([corner, ...cols.map((c) => c.label)]);
    else header.push([corner, ...valueNames]);
    const body = rows.map((r) => ({
        cells: [r.depth ? r.label : L.grand, ...cols.flatMap((c) => model.cells.get(`${r.id}|${c.id}`) ?? Array.from({ length: k }, () => null))],
        bold: r.kind != "leaf",
        indent: Math.max(0, r.depth - 1),
    }));
    return { header, body };
};

/** a short sentence for the layout history */
export const describeLayout = (l: PivotLayout): string => {
    const f = (x: PivotField) => (x.by ? `${x.name} (${x.by})` : x.name);
    return [
        `Rows: ${l.rows.map(f).join(", ") || "-"}`,
        `Columns: ${l.cols.map(f).join(", ") || "-"}`,
        `Values: ${l.values.map((v) => (v.field === "" ? "count of rows" : `${v.agg} of ${v.field}`)).join(", ") || "-"}`,
    ].join(" · ");
};
/** what changed between two layouts, line by line */
export const diffLayouts = (a: PivotLayout, b: PivotLayout): Array<string> => {
    const out: Array<string> = [];
    const side = (name: string, x: Array<string>, y: Array<string>) => {
        for (const s of y.filter((z) => !x.includes(z))) out.push(`+ ${name}: ${s}`);
        for (const s of x.filter((z) => !y.includes(z))) out.push(`- ${name}: ${s}`);
    };
    const f = (x: PivotField) => (x.by ? `${x.name} (${x.by})` : x.name);
    const v = (x: PivotValue) => (x.field === "" ? "count of rows" : `${x.agg} of ${x.field}`);
    side("Rows", a.rows.map(f), b.rows.map(f));
    side("Columns", a.cols.map(f), b.cols.map(f));
    side("Values", a.values.map(v), b.values.map(v));
    if (JSON.stringify(a.sort) != JSON.stringify(b.sort)) out.push(`~ Sort: ${b.sort ? `${b.sort.dir} by value ${b.sort.vi + 1}` : "none"}`);
    if (JSON.stringify(a.top) != JSON.stringify(b.top)) out.push(`~ Top values: ${b.top ? `${b.top.n} of ${b.top.field}` : "none"}`);
    if (JSON.stringify(a.filters ?? {}) != JSON.stringify(b.filters ?? {})) out.push("~ Filters changed");
    return out;
};
