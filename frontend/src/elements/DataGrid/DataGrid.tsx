import m from "mithril";
import { VoiceMic } from "@elements/VoiceMic";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { conn, ident, rows as sqlRows, type Row } from "@elements/DataGrid/duck";
import { compile, FUNCTIONS, parseFormula, type FormulaContext, type Node } from "@elements/DataGrid/formula";
import { FormulaBar } from "@elements/DataGrid/FormulaBar";

/**
 * Canvas data grid over a DuckDB-WASM table (Sigma-style): only the visible cells are painted, rows are read from
 * DuckDB in blocks as you scroll, and everything you do to a column (formulas, windows, filters, sort, grouping with
 * subtotals, formats, highlights, details) runs as DuckDB SQL in the browser, so a million rows respond like a hundred.
 * The same steps compile to the source's own SQL when the result is saved back as a view or table.
 */
export interface DataGrid {
    /** DuckDB table holding the result */
    table: string;
    columns: Array<{ name: string; type: string }>;
    /** rows loaded into DuckDB, the request cap, and how long the query took */
    loaded: number;
    maxRows?: number;
    capped?: boolean;
    elapsedMs?: number;
    /** rows are still arriving (appended while you work) */
    loading?: boolean;
    /** a new value per query run: a run with other columns starts the grid over (the same columns keep its steps) */
    run?: number;
    /** the PulseIQ question this run answers: the result opens on its chart, drawn the way the question asks */
    ask?: string;
    /** the source's SQL dialect (postgresql, mysql, mssql, oracledb, snowflake, bigquery, databricks) */
    platform?: string;
    /** the composable engine that ran the query (instead of the source), and the statement it ran */
    engine?: string;
    engineSql?: string;
    /** the catalogs the engine attached for this run (several on a cross-platform join), and "engine" when the SQL ran as written */
    catalogs?: Array<{ name: string; platform: string }>;
    engineDialect?: string;
    /** changed to open the Visualization tab (the chart in a PulseIQ answer was clicked) */
    showChart?: number;
    /** the chart on the Visualization tab, each time it changes (Explorer adds it to a dashboard) */
    onChart?: (spec: import("@elements/DataGrid/AutoChart").ChartSpec) => void;
    /** tables a column can be looked up in (Explorer: the tables of the source in the tree) */
    lookupSources?: () => Promise<Array<{ id: string; name: string; path?: string }>>;
    /** loads a table into DuckDB for a lookup (its rows, at most a cap) */
    loadLookup?: (
        id: string,
        path?: string,
    ) => Promise<{
        table: string;
        columns: Array<{ name: string; type: string }>;
        path: string;
        rows: number;
        capped: boolean;
    }>;
    /** a formula from plain English (PulseIQ, with the company's KPI and glossary definitions) */
    aiFormula?: (
        prompt: string,
        columns: Array<{ name: string; type: string; samples: Array<string> }>,
        functions: string,
        previous?: { formula: string; error: string },
    ) => Promise<{ name: string; formula: string; format?: string; explanation?: string; definition?: string }>;
    /** answers a prompt for a batch of distinct values (an AI column) */
    aiColumn?: (input: { prompt: string; kind: string; categories?: Array<string>; values: Array<string> }) => Promise<{
        answers: Array<unknown>;
        costUsd?: number | null;
        model?: string;
    }>;
    /**
     * Warehouse mode: runs one of the grid's queries (DuckDB SQL over __vp_source__) in the source and returns its rows,
     * for results larger than what was loaded into the browser.
     */
    remote?: (transform: string, limit: number) => Promise<Array<Row>>;
    /** the source's own SQL for one of the grid's statements (translated and read-only checked, not run) */
    sourceSql?: (transform: string) => Promise<string>;
    /** the grid's steps saved with the query, applied once its rows are in */
    steps?: GridSteps | null;
    /** told the grid's steps each time they change (Explorer saves them with the query) */
    onSteps?: (steps: GridSteps) => void;
    /**
     * The rows the grid shows (its filters, search, calculated columns), as a DuckDB view: the Visualization tab draws
     * from it, so a filter in Results changes the chart too. `key` changes whenever those rows do.
     */
    onShown?: (shown: { table: string; columns: Array<{ name: string; type: string }>; key: string } | null) => void;
    /** what the catalog knows about a result column: its meaning, classification and data-quality rules */
    columnMeta?: (name: string) => Promise<ColumnMeta | undefined>;
    /**
     * Save to source (Sigma-style write-back): receives the grid's steps — calculated columns, filters, search, visible
     * columns, grouping — as one DuckDB SELECT over the table __vp_source__ (the query that produced the rows).
     */
    onSave?: (transform: string, summary: string) => void;
    /**
     * Apply to query: the grid's steps become the query's SQL (in the source's dialect). Resolves true when the editor
     * took it; the grid then clears its steps, since the next run already has them.
     */
    onToSql?: (transform: string, summary: string) => Promise<boolean>;
    /**
     * Save to WorkIQ: receives a function returning the rows as shown (visible and calculated columns, filters, search,
     * sort; at most a sheet's 1,048,575 rows) as an Arrow IPC stream, to become an Excel workbook.
     */
    onSaveWorkbook?: (rows: () => Promise<Uint8Array>, summary: string) => void;
    /** Open as linked sheet: a WorkIQ spreadsheet whose range holds this query's rows and refreshes */
    onLinkSheet?: () => void;
}

/** A source column as the catalog describes it (Explorer reads it from the table's definitions). */
export interface ColumnMeta {
    table?: string;
    column?: string;
    description?: string;
    classification?: string;
    sensitivity?: string;
    rules?: Array<{
        label: string;
        pattern?: string;
        allowed?: Array<string>;
        maxMissingPct?: number;
        notNull?: boolean;
    }>;
}

type Filter = string | { in: Array<string | null> } | { from?: string; to?: string } | { expr: string; label: string };
type Fmt = { kind: "auto" | "number" | "currency" | "percent" | "date"; decimals?: number; date?: string };
type Highlight = { kind: "scale" | "bars" | "rule"; op?: string; value?: string; color?: string };
type Agg = "sum" | "avg" | "min" | "max" | "count" | "countDistinct" | "median";
type Computed = { name: string; text: string; ast: Node; type: string };
/** Everything done in the grid, as saved with the query (formulas as typed; lookups by table; AI answers kept). */
export interface GridSteps {
    v: 1;
    computed: Array<{ name: string; text: string }>;
    lookups: Array<{
        label: string;
        sourceId: string;
        path: string;
        ourKey: string;
        theirKey: string;
        cast: boolean;
        cols: Lookup["cols"];
    }>;
    aiCols: Array<{ name: string; from: string; kind: string; prompt: string; answers: Array<[string, unknown]> }>;
    sorts: Array<{ col: string; dir: "ASC" | "DESC" }>;
    filters: Record<string, Filter>;
    search: string;
    hidden: Array<string>;
    widths: Record<string, number>;
    labels: Record<string, string>;
    formats: Record<string, Fmt>;
    casts: Record<string, string>;
    highlights: Record<string, Highlight>;
    group: { by: Array<string>; aggs: Record<string, Agg>; collapsed: Array<string> };
    /** the Pivot tab's layout (rows, columns, values, sort, collapsed groups); older saved queries have none */
    pivot?: import("@elements/DataGrid/pivotModel").PivotLayout;
}
type LookupAgg = "value" | "sum" | "avg" | "min" | "max" | "count" | "countDistinct";
/** a column brought in from another table, matched on a key (Sigma's Lookup / Rollup) */
type Lookup = {
    label: string;
    /** the table's id (to load it again when the query is reopened) */
    sourceId: string;
    table: string;
    path: string;
    ourKey: string;
    theirKey: string;
    /** the keys are compared as text (their types differ) */
    cast: boolean;
    cols: Array<{ name: string; as: string; agg: LookupAgg; type: string }>;
};
/** a column the AI filled: one answer per distinct value of another column */
type AiCol = { name: string; from: string; table: string; kind: string; answers: Map<string, unknown>; prompt: string };
const LOOKUP_SQL: Record<LookupAgg, (c: string) => string> = {
    value: (c) => `max(${c})`,
    sum: (c) => `sum(${c})`,
    avg: (c) => `avg(${c})`,
    min: (c) => `min(${c})`,
    max: (c) => `max(${c})`,
    count: (c) => `count(${c})`,
    countDistinct: (c) => `count(DISTINCT ${c})`,
};
/** distinct values an AI column answers at most, and values per call */
const AI_MAX = 2000,
    AI_BATCH = 50;
/** an AI cost as people read it: tiny amounts aren't shown as $0.0000 */
const money = (x: number) => (x <= 0 ? "$0" : x < 0.001 ? "< $0.001" : x < 1 ? `$${x.toFixed(3)}` : `$${x.toFixed(2)}`);

const ROW = 26,
    /** the header row; the column profiles (histograms, top values) add a band under it */
    HEAD_BASE = 30,
    PROF_H = 50,
    BLOCK = 500,
    PAD = 8,
    MAX_SCROLL = 30_000_000, // browsers cap element height (~33.5M px): taller results scroll proportionally
    ROWNUM = "__vp_row",
    COUNT = "__vp_rows",
    DEPTH = "__depth";

const isNum = (t: string) =>
    /^(TINYINT|SMALLINT|INTEGER|BIGINT|HUGEINT|UTINYINT|USMALLINT|UINTEGER|UBIGINT|FLOAT|DOUBLE|REAL|DECIMAL)/i.test(t);
/** a catalog's platform (X-VP-Catalogs) → its logo */
const catalogIcon = (platform: string) =>
    platform == "Databricks"
        ? "/images/platforms/databricks.png"
        : platform == "Snowflake"
          ? "/images/platforms/snowflake.png"
          : platform == "BigQuery"
            ? "/images/platforms/google_bigquery.png"
            : undefined;
const isDate = (t: string) => /^(DATE|TIMESTAMP)/i.test(t);
/** DECIMAL and 128-bit integers arrive from DuckDB-WASM as Arrow big numbers (and decimals lose their scale): the
 * grid reads them as DOUBLE. Saved queries keep the source's types. */
const isWide = (t: string) => /^(DECIMAL|NUMERIC|HUGEINT|UHUGEINT)/i.test(t);
const isText = (t: string) => /VARCHAR|TEXT|STRING|CHAR/i.test(t);
const sqlStr = (s: string) => `'${s.replace(/'/g, "''")}'`;
const nf = new Intl.NumberFormat(undefined, { maximumFractionDigits: 4 });
const AVERAGED = /(rate|ratio|pct|percent|share|avg|average|mean|score|margin_pct)/i;
/** identifiers (ORDER_ID, customerKey…): numbers, but summing them means nothing */
const IDENTIFIER = { test: (n: string) => /(^|[_\s])(id|key)$/i.test(n) || /[a-z](Id|Key)$/.test(n) };
const AGG_LABEL: Record<Agg, string> = {
    sum: $L.l2653,
    avg: $L.l2654,
    min: $L.l2655,
    max: $L.l2656,
    count: $L.l2657,
    countDistinct: $L.l2658,
    median: $L.l2659,
};
const AGG_SQL: Record<Agg, (c: string) => string> = {
    sum: (c) => `sum(${c})`,
    avg: (c) => `avg(${c})`,
    min: (c) => `min(${c})`,
    max: (c) => `max(${c})`,
    count: (c) => `count(${c})`,
    countDistinct: (c) => `count(DISTINCT ${c})`,
    median: (c) => `median(${c})`,
};
const COLORS: Record<string, string> = {
    green: "34,160,90",
    red: "220,60,60",
    amber: "230,150,20",
    blue: "59,110,240",
};
const CASTS = ["DOUBLE", "BIGINT", "VARCHAR", "DATE", "TIMESTAMP", "BOOLEAN"];

const asDate = (v: unknown) =>
    v instanceof Date
        ? v
        : typeof v == "number"
          ? new Date(v)
          : typeof v == "string" && /^\d{4}-\d{2}-\d{2}/.test(v)
            ? new Date(v)
            : null;
const fmt = (v: unknown, type: string, f?: Fmt): string => {
    if (v === null || v === undefined) return "null";
    if (f && f.kind != "auto") {
        const n = typeof v == "bigint" ? Number(v) : typeof v == "number" ? v : Number(v);
        const d = f.decimals ?? (f.kind == "percent" ? 1 : f.kind == "currency" ? 2 : 0);
        if (f.kind == "number" && Number.isFinite(n))
            return n.toLocaleString(undefined, { minimumFractionDigits: d, maximumFractionDigits: d });
        if (f.kind == "currency" && Number.isFinite(n))
            return n.toLocaleString(undefined, {
                style: "currency",
                currency: "USD",
                minimumFractionDigits: d,
                maximumFractionDigits: d,
            });
        if (f.kind == "percent" && Number.isFinite(n))
            return (n * 100).toLocaleString(undefined, { minimumFractionDigits: d, maximumFractionDigits: d }) + "%";
        if (f.kind == "date") {
            const dt = asDate(v);
            if (dt && !isNaN(+dt)) {
                const o = (opts: Intl.DateTimeFormatOptions) =>
                    dt.toLocaleDateString("en-US", { ...opts, timeZone: "UTC" });
                switch (f.date) {
                    case "MMM D, YYYY":
                        return o({ month: "short", day: "numeric", year: "numeric" });
                    case "MMM YYYY":
                        return o({ month: "short", year: "numeric" });
                    case "YYYY":
                        return String(dt.getUTCFullYear());
                    case "Q YYYY":
                        return `Q${Math.floor(dt.getUTCMonth() / 3) + 1} ${dt.getUTCFullYear()}`;
                    case "YYYY-MM-DD HH:mm":
                        return dt.toISOString().slice(0, 16).replace("T", " ");
                    default:
                        return dt.toISOString().slice(0, 10);
                }
            }
        }
    }
    if (typeof v == "bigint") return v.toLocaleString();
    if (typeof v == "number") {
        if (isDate(type))
            return new Date(v)
                .toISOString()
                .slice(0, /^DATE$/i.test(type) ? 10 : 19)
                .replace("T", " ");
        return Number.isFinite(v) ? nf.format(v) : String(v);
    }
    if (v instanceof Date)
        return v
            .toISOString()
            .slice(0, /^DATE$/i.test(type) ? 10 : 19)
            .replace("T", " ");
    if (typeof v == "boolean") return v ? "true" : "false";
    if (typeof v == "object") return JSON.stringify(v, (_k, x) => (typeof x == "bigint" ? Number(x) : x));
    return String(v);
};

/** A filter typed in a column menu: numbers accept >, <, >=, <=, =, a..b; anything else is "contains". */
const textFilterSql = (c: string, type: string, text: string, portable = false) => {
    const t = text.trim();
    if (!t) return "";
    if (isNum(type)) {
        const range = t.match(/^(-?[\d.]+)\s*\.\.\s*(-?[\d.]+)$/);
        if (range) return `${c} BETWEEN ${+range[1]!} AND ${+range[2]!}`;
        const op = t.match(/^(>=|<=|<>|!=|>|<|=)\s*(-?[\d.]+)$/);
        if (op) return `${c} ${op[1] == "!=" ? "<>" : op[1]} ${+op[2]!}`;
        if (/^-?[\d.]+$/.test(t)) return `${c} = ${+t}`;
    }
    if (t.toLowerCase() == "null") return `${c} IS NULL`;
    // portable (saved to a source): LOWER … LIKE works in every dialect (T-SQL has no ILIKE)
    if (portable)
        return `LOWER(${isText(type) ? c : `CAST(${c} AS VARCHAR(4000))`}) LIKE ${sqlStr(`%${t.toLowerCase()}%`)}`;
    return `CAST(${c} AS VARCHAR) ILIKE ${sqlStr(`%${t}%`)}`;
};
const filterSql = (col: string, type: string, f: Filter, portable = false): string => {
    const c = ident(col);
    if (typeof f == "string") return textFilterSql(c, type, f, portable);
    if ("in" in f) {
        if (!f.in.length) return "FALSE";
        const vals = f.in.filter((v): v is string => v !== null);
        const parts = [
            vals.length ? `CAST(${c} AS VARCHAR${portable ? "(4000)" : ""}) IN (${vals.map(sqlStr).join(", ")})` : "",
            f.in.includes(null) ? `${c} IS NULL` : "",
        ].filter(Boolean);
        return `(${parts.join(" OR ")})`;
    }
    if ("expr" in f) return f.expr;
    const parts = [
        f.from
            ? `${c} >= CAST(${sqlStr(f.from)} AS ${isDate(type) && /TIMESTAMP/i.test(type) ? "TIMESTAMP" : "DATE"})`
            : "",
        f.to ? `${c} < CAST(${sqlStr(f.to)} AS DATE) + INTERVAL 1 DAY` : "",
    ].filter(Boolean);
    return parts.join(" AND ");
};
const filterLabel = (f: Filter) =>
    typeof f == "string"
        ? f
        : "in" in f
          ? f.in.length <= 2
              ? f.in.map((v) => v ?? "null").join(", ")
              : `${f.in.length} ${$L.l2660}`
          : "expr" in f
            ? f.label
            : `${f.from ?? "…"} → ${f.to ?? "…"}`;
const hasFilter = (f: Filter | undefined) =>
    f !== undefined && (typeof f == "string" ? !!f.trim() : "in" in f || "expr" in f || !!(f.from || f.to));

/** a column's profile for the band under the header */
type ColumnProfile = {
    kind: "number" | "date" | "text";
    min?: number;
    max?: number;
    bins?: Array<number>;
    top?: Array<{ v: string; share: number }>;
    distinct?: number;
    /** every value different (an id) */
    unique?: boolean;
    nulls: number;
};

export const DataGrid: m.ClosureComponent<DataGrid> = ({ attrs }) => {
    let a = attrs;
    /** the header's height: names, plus the profile band when it is on */
    let HEAD = HEAD_BASE;
    const PROFILE_KEY = "vp.grid.profiles";
    const state = {
        sorts: [] as Array<{ col: string; dir: "ASC" | "DESC" }>,
        filters: {} as Record<string, Filter>,
        search: "",
        hidden: new Set<string>(),
        computed: [] as Array<Computed>,
        lookups: [] as Array<Lookup>,
        /** the view runs in the warehouse (all rows) instead of on the rows loaded into the browser */
        remote: false,
        /**
         * Column profiles, as Snowflake shows above each column, computed in the browser on the rows shown (no
         * warehouse cost): numbers and dates as a histogram with min and max, text as its top values and distinct count.
         */
        profileOn: (() => {
            try {
                return localStorage.getItem("vp.grid.profiles") != "off";
            } catch {
                return true;
            }
        })(),
        profiles: new Map<string, ColumnProfile>(),
        profileKey: "",
        /** a count is being read (in warehouse mode it takes a moment) */
        counting: false,
        aiCols: [] as Array<AiCol>,
        lookupPanel: null as null | LookupPanel,
        aiPanel: null as null | AiPanel,
        widths: {} as Record<string, number>,
        labels: {} as Record<string, string>,
        formats: {} as Record<string, Fmt>,
        casts: {} as Record<string, string>,
        highlights: {} as Record<string, Highlight>,
        stats: {} as Record<string, { min: number; max: number }>,
        group: { by: [] as Array<string>, aggs: {} as Record<string, Agg>, collapsed: new Set<string>() },
        count: a.loaded,
        countMs: 0,
        version: 0,
        sel: null as null | { r1: number; c1: number; r2: number; c2: number },
        menu: null as null | {
            col: string;
            x: number;
            y: number;
            filter: string;
            values?: Array<{ v: string | null; n: number }>;
            picked?: Set<string | null>;
            valueSearch?: string;
            from?: string;
            to?: string;
            label: string;
        },
        bar: null as null | { index?: number; name: string; text: string },
        details: null as null | { col: string; data?: DetailData },
        groupPanel: false,
    };
    const blocks = new Map<number, Array<Row> | "loading">();
    let root: HTMLElement, canvas: HTMLCanvasElement, scroller: HTMLElement, spacer: HTMLElement;
    let searchTimer = 0;
    let raf = 0,
        resize: ResizeObserver | undefined,
        /** the light / dark switch: the canvas reads its colours from the page, so it paints again with the new ones */
        themeWatch: MutationObserver | undefined,
        themeTimer = 0,
        dragging: null | { kind: "resize"; col: string; x0: number; w0: number } | { kind: "select" } = null;
    const theme = {
        bg: "#fff",
        head: "#f4f5f7",
        line: "#e5e7eb",
        text: "#111",
        muted: "#888",
        accent: "#3b82f6",
        sel: "rgba(59,130,246,.12)",
    };

    // ------------------------------------------------------------ columns and SQL

    /** the result's columns (with their cast type) plus calculated ones */
    const baseCols = () => [
        ...a.columns.map((c) => ({ name: c.name, type: state.casts[c.name] ?? (isWide(c.type) ? "DOUBLE" : c.type) })),
        ...state.lookups.flatMap((l) =>
            l.cols.map((c) => ({
                name: c.as,
                type: c.agg == "count" || c.agg == "countDistinct" ? "BIGINT" : isWide(c.type) ? "DOUBLE" : c.type,
            })),
        ),
        ...state.aiCols.map((c) => ({
            name: c.name,
            type: c.kind == "number" ? "DOUBLE" : c.kind == "yesno" ? "BOOLEAN" : "VARCHAR",
        })),
    ];
    const detailCols = () => [
        ...baseCols(),
        ...state.computed.map((c) => ({ name: c.name, type: isWide(c.type) ? "DOUBLE" : c.type })),
    ];
    const typeOf = (col: string) =>
        viewCols().find((c) => c.name == col)?.type ?? detailCols().find((c) => c.name == col)?.type ?? "";
    const grouped = () => state.group.by.filter((g) => detailCols().some((c) => c.name == g));
    const aggOf = (col: string): Agg => state.group.aggs[col] ?? (AVERAGED.test(col) ? "avg" : "sum");
    /** measures of a grouped view: the visible numeric columns that aren't groups */
    const measures = () =>
        detailCols().filter(
            (c) =>
                isNum(c.type) &&
                !grouped().includes(c.name) &&
                !state.hidden.has(c.name) &&
                (!IDENTIFIER.test(c.name) || state.group.aggs[c.name] !== undefined),
        );
    /** what the grid shows: detail columns, or groups + rolled-up measures + row count */
    const viewCols = (): Array<{ name: string; type: string }> => {
        const g = grouped();
        if (!g.length) return detailCols();
        return [
            ...g.map((n) => detailCols().find((c) => c.name == n)!),
            ...measures().map((c) => ({
                name: c.name,
                type: ["count", "countDistinct"].includes(aggOf(c.name)) ? "BIGINT" : "DOUBLE",
            })),
            { name: COUNT, type: "BIGINT" },
        ];
    };
    const visibleCols = () => viewCols().filter((c) => !state.hidden.has(c.name) || grouped().includes(c.name));
    const labelOf = (col: string) => {
        if (col == COUNT) return $L.l2661;
        const base = state.labels[col] ?? col;
        return grouped().length && !grouped().includes(col) ? `${AGG_LABEL[aggOf(col)]} ${$L.l2662} ${base}` : base;
    };

    /** the order windows follow: the grid's sort, else the first date column, else the order rows arrived in */
    const windowOrder = (available: Array<{ name: string; type: string }>) => {
        const names = new Set(available.map((c) => c.name));
        const sorted = state.sorts.filter((s) => names.has(s.col)).map((s) => `${ident(s.col)} ${s.dir} NULLS LAST`);
        const date = available.find((c) => isDate(c.type));
        return [...(sorted.length ? sorted : date ? [`${ident(date.name)} ASC NULLS LAST`] : []), ident(ROWNUM)].join(
            ", ",
        );
    };
    const contextFor = (i: number): FormulaContext => {
        const available = [...baseCols(), ...state.computed.slice(0, i).map((c) => ({ name: c.name, type: c.type }))];
        return {
            partition: grouped()
                .filter((g) => available.some((c) => c.name == g))
                .map(ident),
            order: windowOrder(available),
        };
    };
    const namesBefore = (i: number) => [
        ...baseCols().map((c) => c.name),
        ...state.computed.slice(0, i).map((c) => c.name),
    ];
    /** base rows with casts and a row number (DuckDB's rowid here; a constant in the saved query) */
    const base = (portable = false, castWide = !portable) => {
        const list = a.columns
            .map((c) =>
                state.casts[c.name]
                    ? `TRY_CAST(${ident(c.name)} AS ${state.casts[c.name]}) AS ${ident(c.name)}`
                    : castWide && isWide(c.type)
                      ? `CAST(${portable ? `s.${ident(c.name)}` : ident(c.name)} AS DOUBLE) AS ${ident(c.name)}`
                      : portable
                        ? `s.${ident(c.name)}`
                        : ident(c.name),
            )
            .join(", ");
        return portable
            ? // saved views have no row order: windows order by the sort / date column, ties as the warehouse reads them
              // (ROW_NUMBER() OVER () is not valid T-SQL)
              `SELECT ${list}, 0 AS ${ident(ROWNUM)} FROM __vp_source__ AS s`
            : `SELECT ${list}, rowid AS ${ident(ROWNUM)} FROM ${ident(a.table)}`;
    };
    /**
     * A key as text that matches across types: 382, 382.0 and "382" are one key. Engines return the same column as an
     * exact decimal or a double (Snowflake NUMBER through an Iceberg engine vs the warehouse), and their texts differ.
     */
    const keyText = (e: string) => `COALESCE(CAST(TRY_CAST(${e} AS DOUBLE) AS VARCHAR), CAST(${e} AS VARCHAR))`;
    /** a lookup: the other table rolled up per key (one row each), LEFT JOINed on the key */
    const lookupStep = (prev: string, lk: Lookup, i: number, portable: boolean, castWide = !portable) => {
        // in the browser a mixed-type key is compared as normalised text; the warehouse's SQL keeps a plain cast
        const key = (e: string) => (lk.cast ? (portable ? `CAST(${e} AS VARCHAR(4000))` : keyText(e)) : e);
        const src = portable ? lk.path : ident(lk.table);
        const values = lk.cols.map((c, j) => {
            const v = LOOKUP_SQL[c.agg](ident(c.name));
            return `${castWide && isWide(c.type) && c.agg != "count" && c.agg != "countDistinct" ? `CAST(${v} AS DOUBLE)` : v} AS ${ident(`__v${j}`)}`;
        });
        return `(SELECT b${i}.*, ${lk.cols.map((c, j) => `l${i}.${ident(`__v${j}`)} AS ${ident(c.as)}`).join(", ")} FROM ${prev} AS b${i} LEFT JOIN (SELECT ${key(`s${i}.${ident(lk.theirKey)}`)} AS ${ident("__k")}, ${values.join(", ")} FROM ${src} AS s${i} GROUP BY ${key(`s${i}.${ident(lk.theirKey)}`)}) AS l${i} ON ${key(`b${i}.${ident(lk.ourKey)}`)} = l${i}.${ident("__k")})`;
    };
    /** an AI column: its answers (a DuckDB table here; a CASE over the values in the saved query, valid in every dialect) */
    const aiStep = (prev: string, ac: AiCol, i: number, portable: boolean) => {
        const typed = (v: string) =>
            ac.kind == "number" ? `TRY_CAST(${v} AS DOUBLE)` : ac.kind == "yesno" ? `TRY_CAST(${v} AS BOOLEAN)` : v;
        if (!portable)
            return `(SELECT q${i}.*, ${typed(`a${i}.v`)} AS ${ident(ac.name)} FROM ${prev} AS q${i} LEFT JOIN ${ident(ac.table)} AS a${i} ON CAST(q${i}.${ident(ac.from)} AS VARCHAR) = a${i}.k)`;
        const lit = (v: unknown) =>
            v === null || v === undefined
                ? "NULL"
                : ac.kind == "number" && Number.isFinite(Number(v))
                  ? String(Number(v))
                  : ac.kind == "yesno"
                    ? v === true || /^true$/i.test(String(v))
                        ? "TRUE"
                        : "FALSE"
                    : sqlStr(String(v));
        const whens = [...ac.answers]
            .filter(([, v]) => v !== null && v !== undefined)
            .map(([k, v]) => `WHEN ${sqlStr(k)} THEN ${lit(v)}`);
        return `(SELECT q${i}.*, ${whens.length ? `CASE CAST(q${i}.${ident(ac.from)} AS VARCHAR(4000)) ${whens.join(" ")} END` : "NULL"} AS ${ident(ac.name)} FROM ${prev} AS q${i})`;
    };
    /** the detail rows: lookups and AI columns join the base, then each calculated column is a step over the one before */
    /** where a query runs: the loaded rows (local), the warehouse for the view (remote), or a saved view / table (save) */
    type Mode = "local" | "remote" | "save";
    const viewMode = (): Mode => (state.remote ? "remote" : "local");
    const detail = (mode: Mode = viewMode(), upTo = state.computed.length) =>
        state.computed.slice(0, upTo).reduce(
            (q, c, i) => {
                const e = compile(c.ast, namesBefore(i), contextFor(i));
                // alias.* (Oracle rejects a bare * next to other columns)
                return `(SELECT c${i}.*, ${mode != "save" && isWide(c.type) ? `CAST(${e} AS DOUBLE)` : e} AS ${ident(c.name)} FROM ${q} AS c${i})`;
            },
            state.aiCols.reduce(
                (q, ac, i) => aiStep(q, ac, i, mode != "local"),
                state.lookups.reduce(
                    (q, lk, i) => lookupStep(q, lk, i, mode != "local", mode != "save"),
                    `(${base(mode != "local", mode != "save")})`,
                ),
            ),
        );

    const where = (portable = state.remote, except?: string) => {
        const parts = Object.entries(state.filters)
            .filter(([col, f]) => col != except && hasFilter(f))
            .map(([col, f]) => filterSql(col, detailCols().find((c) => c.name == col)?.type ?? "", f, portable))
            .filter(Boolean);
        const q = state.search.trim();
        if (q) {
            // text columns only: casting every number and date of a million rows to text is what makes search slow
            const text = detailCols()
                .filter((c) => isText(c.type))
                .map((c) =>
                    portable
                        ? `LOWER(${ident(c.name)}) LIKE ${sqlStr(`%${q.toLowerCase()}%`)}`
                        : `${ident(c.name)} ILIKE ${sqlStr(`%${q}%`)}`,
                );
            if (text.length) parts.push(`(${text.join(" OR ")})`);
        }
        return parts.length ? ` WHERE ${parts.join(" AND ")}` : "";
    };

    /** grouped view: ROLLUP over the group columns (subtotal rows above their children, grand total last) */
    const groupedSql = () => {
        const g = grouped();
        const flags = g.map((x, i) => `GROUPING(${ident(x)}) AS ${ident(`__g${i}`)}`);
        const inner = `SELECT ${[
            ...g.map(ident),
            ...measures().map(
                (c) =>
                    `CAST(${AGG_SQL[aggOf(c.name)](ident(c.name))} AS ${["count", "countDistinct"].includes(aggOf(c.name)) ? "BIGINT" : "DOUBLE"}) AS ${ident(c.name)}`,
            ),
            `count(*)::BIGINT AS ${ident(COUNT)}`,
            ...flags,
            // each group key as text: what collapsing a group matches on
            ...g.map((x, i) => `CAST(${ident(x)} AS VARCHAR) AS ${ident(`__k${i}`)}`),
            `${g.length} - (${g.map((x) => `GROUPING(${ident(x)})`).join(" + ")}) AS ${ident(DEPTH)}`,
        ].join(", ")} FROM ${detail()} AS d${where()} GROUP BY ROLLUP (${g.map(ident).join(", ")})`;
        // collapsed groups hide what is under them
        const hide = [...state.group.collapsed].map((key) => {
            const vals = JSON.parse(key) as Array<string | null>;
            return `NOT (${vals
                .map((v, i) =>
                    v === null ? `${ident(g[i]!)} IS NULL` : `CAST(${ident(g[i]!)} AS VARCHAR) = ${sqlStr(v)}`,
                )
                .concat(`${ident(DEPTH)} > ${vals.length}`)
                .join(" AND ")})`;
        });
        return `(SELECT * FROM (${inner}) AS r${hide.length ? ` WHERE ${hide.join(" AND ")}` : ""})`;
    };
    /** groups sorted by key, or by a measure at their own level (largest region first, then its largest airports) */
    const groupedOrder = () => {
        const g = grouped(),
            s = state.sorts[0],
            byMeasure = s && !g.includes(s.col) ? s : null,
            byKey = s && g.includes(s.col) ? s : null;
        const parts: Array<string> = [];
        g.forEach((x, i) => {
            parts.push(`${ident(`__g${i}`)} ASC`);
            if (byMeasure) {
                // the measure of this group's own subtotal row, shared by everything under it
                const at = `${ident(DEPTH)} = ${i + 1}`;
                parts.push(
                    `max(CASE WHEN ${at} THEN ${ident(byMeasure.col)} END) OVER (PARTITION BY ${g
                        .slice(0, i + 1)
                        .map(ident)
                        .join(", ")}) ${byMeasure.dir} NULLS LAST`,
                );
            }
            parts.push(`${ident(x)} ${byKey?.col == x ? byKey.dir : "ASC"} NULLS LAST`);
            if (i + 1 < g.length) parts.push(`${ident(`__g${i + 1}`)} DESC`);
        });
        return ` ORDER BY ${parts.join(", ")}`;
    };
    const order = () =>
        ` ORDER BY ${[...state.sorts.filter((s) => detailCols().some((c) => c.name == s.col)).map((s) => `${ident(s.col)} ${s.dir} NULLS LAST`), ident(ROWNUM)].join(", ")}`;
    /** the rows on screen, in order */
    const viewSql = () =>
        grouped().length
            ? `SELECT * FROM ${groupedSql()} AS v${groupedOrder()}`
            : `SELECT * FROM ${detail()} AS d${where()}${order()}`;
    const viewFrom = () =>
        grouped().length ? `${groupedSql()} AS v` : `(SELECT * FROM ${detail()} AS d${where()}) AS v`;

    /** a group row's key (its group values as the database writes them), for collapsing */
    const keyOf = (row: Row, depth: number) =>
        JSON.stringify(Array.from({ length: depth }, (_, i) => (row[`__k${i}`] as string | null) ?? null));
    const numWidth = () => Math.max(48, 14 + String(state.count).length * 8);
    const widthOf = (c: { name: string; type: string }) =>
        state.widths[c.name] ?? (grouped().includes(c.name) ? 200 : isNum(c.type) ? 130 : isDate(c.type) ? 150 : 170);
    const totalWidth = () => numWidth() + visibleCols().reduce((s, c) => s + widthOf(c), 0);
    const contentHeight = () => HEAD + state.count * ROW;
    const scale = () => Math.max(1, contentHeight() / MAX_SCROLL);

    /** runs a view query where the view lives: DuckDB, or the warehouse in warehouse mode */
    const viewRun = (sql: string, limit = BLOCK) => (state.remote && a.remote ? a.remote(sql, limit) : sqlRows(sql));
    /** Re-reads the count and drops cached blocks after any change; refreshes the highlight ranges. */
    /** keep the "shown rows" view in step with the grid (local mode: the loaded rows; the warehouse mode has no local copy) */
    let shownKey = "";
    const publishShown = async () => {
        if (!a.onShown) return;
        if (state.remote) {
            shownKey && a.onShown(null);
            shownKey = "";
            return;
        }
        const body = `SELECT * FROM ${detail("local")} AS d${where(false)}`;
        if (body == shownKey) return;
        const name = `${a.table}__shown`;
        await sqlRows(`CREATE OR REPLACE VIEW ${ident(name)} AS ${body}`);
        shownKey = body;
        a.onShown({ table: name, columns: detailCols(), key: body });
    };
    const refresh = async () => {
        const v = ++state.version;
        setTimeout(() => void computeProfiles(), 0);
        publishShown().catch(() => undefined);
        blocks.clear();
        const t0 = performance.now();
        state.counting = true;
        if (state.remote) m.redraw();
        try {
            const r = await viewRun(`SELECT count(*)::BIGINT AS n FROM ${viewFrom()}`, 1);
            if (v != state.version) return;
            state.count = Number(r[0]?.n ?? 0);
            state.countMs = Math.round(performance.now() - t0);
            state.counting = false;
            const hl = Object.keys(state.highlights).filter(
                (c) => state.highlights[c]!.kind != "rule" && viewCols().some((x) => x.name == c),
            );
            if (hl.length) {
                const leaf = grouped().length ? ` WHERE ${ident(DEPTH)} = ${grouped().length}` : "";
                const [s] = await viewRun(
                    `SELECT ${hl.map((c, i) => `min(${ident(c)})::DOUBLE AS mn${i}, max(${ident(c)})::DOUBLE AS mx${i}`).join(", ")} FROM ${viewFrom()}${leaf}`,
                );
                hl.forEach(
                    (c, i) => (state.stats[c] = { min: Number(s?.[`mn${i}`] ?? 0), max: Number(s?.[`mx${i}`] ?? 0) }),
                );
            }
        } catch (e) {
            state.counting = false;
            const msg = String((e as Error).message ?? e);
            // the result is being loaded again (a new run replaces the table): nothing to report, the next rows refresh
            if (!/does not exist/i.test(msg)) $U.toast.open({ type: "error", message: msg.replace(/^.*?Error: /, "") });
        }
        layout();
        m.redraw();
    };

    const block = (b: number) => {
        const got = blocks.get(b);
        if (got) return got == "loading" ? null : got;
        blocks.set(b, "loading");
        const v = state.version;
        viewRun(`${viewSql()} LIMIT ${BLOCK} OFFSET ${b * BLOCK}`)
            .then((r) => {
                if (v != state.version) return;
                blocks.set(b, r);
                draw();
            })
            .catch(() => blocks.delete(b));
        return null;
    };
    const rowAt = (i: number) => block(Math.floor(i / BLOCK))?.[i % BLOCK];

    const readTheme = () => {
        const cs = getComputedStyle(root);
        theme.bg = cs.backgroundColor;
        theme.text = cs.color;
        theme.line = cs.borderTopColor;
        const probe = root.querySelector<HTMLElement>("[data-grid-probe]");
        if (probe) {
            const p = getComputedStyle(probe);
            theme.head = p.backgroundColor;
            theme.accent = p.color;
            theme.muted = p.borderTopColor;
        }
    };

    /** the profile band shows on the plain grid, on the rows in the browser (not grouped, not in warehouse mode) */
    const profilesShown = () => state.profileOn && !grouped().length && !state.remote;
    const syncHead = () => (HEAD = HEAD_BASE + (profilesShown() ? PROF_H : 0));
    /** profile each shown column once the rows change (filters, search, formulas): one small query per column */
    const computeProfiles = async () => {
        if (!profilesShown()) return;
        const src = `(SELECT * FROM ${detail("local")} AS d${where(false)})`;
        const cols = visibleCols().slice(0, 60);
        // the same table name serves every run of the query: the run and its row count say the rows changed
        const key = `${a.run}|${a.loaded}|${src}|${cols.map((c) => c.name).join(",")}`;
        if (key == state.profileKey) return;
        state.profileKey = key;
        const next = new Map<string, ColumnProfile>();
        for (const c of cols) {
            if (state.profileKey != key) return; // the rows changed again: that run takes over
            const q = ident(c.name);
            try {
                if (isNum(c.type) || isDate(c.type)) {
                    const v = isDate(c.type) ? `epoch_ms(CAST(${q} AS TIMESTAMP))::DOUBLE` : `CAST(${q} AS DOUBLE)`;
                    const [s] = await sqlRows(
                        `SELECT min(${v}) AS mn, max(${v}) AS mx, count(*)::BIGINT AS n, count(${q})::BIGINT AS nn FROM ${src}`,
                    );
                    const mn = Number(s?.mn),
                        mx = Number(s?.mx),
                        n = Number(s?.n ?? 0),
                        nn = Number(s?.nn ?? 0);
                    const bins = new Array(12).fill(0);
                    if (Number.isFinite(mn) && Number.isFinite(mx) && mx > mn) {
                        const rows = await sqlRows(
                            `SELECT least(11, floor((${v} - ${mn}) / ${(mx - mn) / 12}))::INT AS k, count(*)::BIGINT AS c FROM ${src} WHERE ${q} IS NOT NULL GROUP BY 1`,
                        );
                        for (const r of rows) bins[Number(r.k)] = Number(r.c);
                    } else if (nn) bins[0] = nn;
                    next.set(c.name, {
                        kind: isDate(c.type) ? "date" : "number",
                        min: mn,
                        max: mx,
                        bins,
                        nulls: n ? (n - nn) / n : 0,
                    });
                } else {
                    const top = await sqlRows(
                        `SELECT CAST(${q} AS VARCHAR) AS v, count(*)::BIGINT AS c FROM ${src} WHERE ${q} IS NOT NULL GROUP BY 1 ORDER BY 2 DESC LIMIT 2`,
                    );
                    const [s] = await sqlRows(
                        `SELECT count(*)::BIGINT AS n, count(${q})::BIGINT AS nn, count(DISTINCT ${q})::BIGINT AS d FROM ${src}`,
                    );
                    const n = Number(s?.n ?? 0),
                        nn = Number(s?.nn ?? 0);
                    next.set(c.name, {
                        kind: "text",
                        top: top.map((r) => ({ v: String(r.v), share: n ? Number(r.c) / n : 0 })),
                        distinct: Number(s?.d ?? 0),
                        unique: nn > 1 && Number(s?.d ?? 0) == nn,
                        nulls: n ? (n - nn) / n : 0,
                    });
                }
            } catch {
                /* a column the profile can't read is left blank */
            }
            state.profiles = new Map(next);
            draw();
        }
    };
    const layout = () => {
        syncHead();
        if (!scroller) return;
        spacer.style.width = `${totalWidth()}px`;
        spacer.style.height = `${Math.min(contentHeight(), MAX_SCROLL)}px`;
        const dpr = window.devicePixelRatio || 1;
        const w = scroller.clientWidth,
            h = scroller.clientHeight;
        canvas.width = Math.round(w * dpr);
        canvas.height = Math.round(h * dpr);
        canvas.style.width = `${w}px`;
        canvas.style.height = `${h}px`;
        draw();
    };

    /** Scroll position in content pixels (scaled for very tall results). */
    const scrollY = () => scroller.scrollTop * scale();

    const draw = () => {
        cancelAnimationFrame(raf);
        raf = requestAnimationFrame(paint);
    };

    /** a rule highlight: does the value meet it */
    const meets = (h: Highlight, v: unknown) => {
        const n = typeof v == "bigint" ? Number(v) : v;
        const x = h.value ?? "";
        const num = Number(x);
        switch (h.op) {
            case ">":
                return Number(n) > num;
            case "<":
                return Number(n) < num;
            case ">=":
                return Number(n) >= num;
            case "<=":
                return Number(n) <= num;
            case "=":
                return String(n) == x;
            case "!=":
                return String(n) != x;
            case "contains":
                return String(n ?? "")
                    .toLowerCase()
                    .includes(x.toLowerCase());
            case "empty":
                return n === null || n === undefined || n === "";
            default:
                return false;
        }
    };

    const paint = () => {
        if (!canvas) return;
        syncHead();
        const ctx = canvas.getContext("2d")!;
        const dpr = window.devicePixelRatio || 1;
        const W = canvas.width / dpr,
            H = canvas.height / dpr;
        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
        ctx.fillStyle = theme.bg;
        ctx.fillRect(0, 0, W, H);
        const font = "12px ui-sans-serif, system-ui, -apple-system, sans-serif",
            bold = "600 12px ui-sans-serif, system-ui, -apple-system, sans-serif";
        ctx.font = font;
        ctx.textBaseline = "middle";
        const cols = visibleCols(),
            g = grouped(),
            nw = numWidth(),
            sx = scroller.scrollLeft,
            sy = scrollY();
        const first = Math.max(0, Math.floor(sy / ROW)),
            last = Math.min(state.count, Math.ceil((sy + H - HEAD) / ROW) + 1);

        // visible columns
        const xs: Array<{ c: (typeof cols)[number]; x: number; w: number; i: number }> = [];
        let x = nw - sx;
        cols.forEach((c, i) => {
            const w = widthOf(c);
            if (x + w > nw && x < W) xs.push({ c, x, w, i });
            x += w;
        });

        const clipText = (text: string, w: number) => {
            if (ctx.measureText(text).width <= w) return text;
            let lo = 0,
                hi = text.length;
            while (lo < hi) {
                const mid = (lo + hi + 1) >> 1;
                if (ctx.measureText(text.slice(0, mid) + "…").width <= w) lo = mid;
                else hi = mid - 1;
            }
            return text.slice(0, lo) + "…";
        };

        // body
        for (let r = first; r < last; r++) {
            const y = HEAD + r * ROW - sy;
            const row = rowAt(r);
            const depth = row && g.length ? Number(row[DEPTH]) : g.length;
            const subtotal = g.length > 0 && depth < g.length;
            if (subtotal) {
                ctx.fillStyle = theme.head;
                ctx.globalAlpha = depth == 0 ? 1 : 0.55 + 0.15 * (g.length - depth);
                ctx.fillRect(nw, y, W, ROW);
                ctx.globalAlpha = 1;
            } else if (r % 2 == 1) {
                ctx.fillStyle = theme.head;
                ctx.globalAlpha = 0.45;
                ctx.fillRect(nw, y, W, ROW);
                ctx.globalAlpha = 1;
            }
            ctx.font = subtotal ? bold : font;
            for (const { c, x, w, i } of xs) {
                const s = state.sel;
                if (
                    s &&
                    r >= Math.min(s.r1, s.r2) &&
                    r <= Math.max(s.r1, s.r2) &&
                    i >= Math.min(s.c1, s.c2) &&
                    i <= Math.max(s.c1, s.c2)
                ) {
                    ctx.fillStyle = theme.sel;
                    ctx.fillRect(x, y, w, ROW);
                }
                if (!row) continue;
                const v = row[c.name];
                // grouped: a group's key sits in its own column on its own row; parents' keys are on their rows
                const gi = g.indexOf(c.name);
                let text: string;
                if (gi >= 0) {
                    if (depth == 0) text = gi == 0 ? $L.l2663 : "";
                    else if (gi == depth - 1) {
                        const key = keyOf(row, depth);
                        const mark = depth < g.length ? (state.group.collapsed.has(key) ? "▸ " : "▾ ") : "";
                        text = mark + fmt(v, c.type, state.formats[c.name]);
                    } else text = "";
                } else text = fmt(v, c.type, state.formats[c.name]);
                // highlights
                const hl = state.highlights[c.name];
                if (hl && v !== undefined && !(subtotal && hl.kind != "rule")) {
                    const n = Number(typeof v == "bigint" ? Number(v) : v),
                        st = state.stats[c.name],
                        t = st && st.max > st.min ? Math.max(0, Math.min(1, (n - st.min) / (st.max - st.min))) : 0;
                    const rgb = COLORS[hl.color ?? (hl.kind == "rule" ? "amber" : "blue")]!;
                    if (hl.kind == "scale" && Number.isFinite(n)) {
                        ctx.fillStyle = `rgba(${rgb},${0.08 + t * 0.5})`;
                        ctx.fillRect(x, y, w, ROW);
                    } else if (hl.kind == "bars" && Number.isFinite(n)) {
                        ctx.fillStyle = `rgba(${rgb},0.28)`;
                        ctx.fillRect(x + 2, y + 4, Math.max(1, (w - 4) * t), ROW - 8);
                    } else if (hl.kind == "rule" && meets(hl, v)) {
                        ctx.fillStyle = `rgba(${rgb},0.22)`;
                        ctx.fillRect(x, y, w, ROW);
                    }
                }
                ctx.fillStyle =
                    v === null || v === undefined ? (gi >= 0 && text ? theme.text : theme.muted) : theme.text;
                const tt = clipText(text, w - PAD * 2);
                if (isNum(c.type) && v !== null && gi < 0) {
                    ctx.textAlign = "right";
                    ctx.fillText(tt, x + w - PAD, y + ROW / 2);
                } else {
                    ctx.textAlign = "left";
                    ctx.fillText(tt, x + PAD, y + ROW / 2);
                }
            }
            ctx.font = font;
            if (!row) {
                ctx.fillStyle = theme.head;
                ctx.fillRect(nw + 8, y + 8, Math.min(W - nw - 16, 220), ROW - 16);
            }
            ctx.strokeStyle = theme.line;
            ctx.beginPath();
            ctx.moveTo(nw, y + ROW - 0.5);
            ctx.lineTo(W, y + ROW - 0.5);
            ctx.stroke();
        }
        // column lines
        ctx.strokeStyle = theme.line;
        for (const { x, w } of xs) {
            ctx.beginPath();
            ctx.moveTo(x + w - 0.5, 0);
            ctx.lineTo(x + w - 0.5, H);
            ctx.stroke();
        }
        // frozen row numbers
        ctx.fillStyle = theme.head;
        ctx.fillRect(0, HEAD, nw, H);
        ctx.fillStyle = theme.muted;
        ctx.textAlign = "right";
        for (let r = first; r < last; r++) ctx.fillText(String(r + 1), nw - PAD, HEAD + r * ROW - sy + ROW / 2);
        ctx.strokeStyle = theme.line;
        ctx.beginPath();
        ctx.moveTo(nw - 0.5, 0);
        ctx.lineTo(nw - 0.5, H);
        ctx.stroke();
        // frozen header
        ctx.fillStyle = theme.head;
        ctx.fillRect(0, 0, W, HEAD);
        ctx.font = bold;
        for (const { c, x, w } of xs) {
            const filtered = hasFilter(state.filters[c.name]);
            const si = state.sorts.findIndex((s) => s.col == c.name);
            const sorted =
                si >= 0 ? `${state.sorts[si]!.dir == "ASC" ? " ▲" : " ▼"}${state.sorts.length > 1 ? si + 1 : ""}` : "";
            const calc = state.computed.some((k) => k.name == c.name) ? "ƒ " : "";
            ctx.fillStyle = filtered || sorted ? theme.accent : theme.text;
            ctx.textAlign = "left";
            ctx.fillText(
                clipText(calc + labelOf(c.name) + sorted + (filtered ? " ⏷" : ""), w - PAD * 2 - 14),
                x + PAD,
                HEAD_BASE / 2,
            );
            ctx.fillStyle = theme.muted;
            ctx.textAlign = "right";
            ctx.fillText("▾", x + w - 6, HEAD_BASE / 2);
            ctx.strokeStyle = theme.line;
            ctx.beginPath();
            ctx.moveTo(x + w - 0.5, 0);
            ctx.lineTo(x + w - 0.5, HEAD);
            ctx.stroke();
        }
        // column profiles: a histogram for numbers and dates, the top values for text
        if (HEAD > HEAD_BASE) {
            const small = "10.5px ui-sans-serif, system-ui, -apple-system, sans-serif";
            const y0 = HEAD_BASE + 4,
                barH = 24;
            const short = (v: number, date: boolean) =>
                !Number.isFinite(v)
                    ? ""
                    : date
                      ? new Date(v).toLocaleDateString(undefined, { year: "2-digit", month: "short", day: "numeric" })
                      : Math.abs(v) >= 1000
                        ? Intl.NumberFormat(undefined, { notation: "compact", maximumFractionDigits: 1 }).format(v)
                        : nf.format(Math.round(v * 100) / 100);
            for (const { c, x, w } of xs) {
                const p = state.profiles.get(c.name);
                ctx.font = small;
                if (!p) {
                    ctx.fillStyle = theme.muted;
                    ctx.textAlign = "left";
                    ctx.fillText("…", x + PAD, y0 + barH / 2);
                    continue;
                }
                if (p.kind != "text") {
                    const top = Math.max(1, ...p.bins!),
                        inner = w - PAD * 2,
                        bw = inner / p.bins!.length;
                    ctx.fillStyle = theme.accent;
                    ctx.globalAlpha = 0.5;
                    p.bins!.forEach((b, i) => {
                        const h = b ? Math.max(2, (b / top) * barH) : 0;
                        h && ctx.fillRect(x + PAD + i * bw + 0.5, y0 + barH - h, Math.max(1, bw - 1.5), h);
                    });
                    ctx.globalAlpha = 1;
                    ctx.fillStyle = theme.muted;
                    ctx.textAlign = "left";
                    ctx.fillText(clipText(short(p.min!, p.kind == "date"), inner / 2 - 2), x + PAD, y0 + barH + 10);
                    ctx.textAlign = "right";
                    ctx.fillText(
                        clipText(
                            p.nulls
                                ? `${short(p.max!, p.kind == "date")} · ${Math.round(p.nulls * 100)}% null`
                                : short(p.max!, p.kind == "date"),
                            inner / 2 - 2,
                        ),
                        x + w - PAD,
                        y0 + barH + 10,
                    );
                } else {
                    const inner = w - PAD * 2;
                    p.top!.forEach((t, i) => {
                        const pct = `${Math.round(t.share * 100)}%`;
                        ctx.textAlign = "right";
                        ctx.fillStyle = theme.muted;
                        ctx.fillText(pct, x + w - PAD, y0 + 6 + i * 14);
                        ctx.textAlign = "left";
                        ctx.fillStyle = i == 0 ? theme.text : theme.muted;
                        ctx.fillText(clipText(t.v, inner - ctx.measureText(pct).width - 6), x + PAD, y0 + 6 + i * 14);
                    });
                    ctx.fillStyle = theme.muted;
                    ctx.textAlign = "left";
                    ctx.fillText(
                        clipText(
                            `${p.unique ? $L.l3174 : `${p.distinct!.toLocaleString()} ${$L.l3171}`}${p.nulls ? ` · ${Math.round(p.nulls * 100)}% ${$L.l3172}` : ""}`,
                            inner,
                        ),
                        x + PAD,
                        y0 + barH + 10,
                    );
                }
                ctx.strokeStyle = theme.line;
                ctx.beginPath();
                ctx.moveTo(x + w - 0.5, HEAD_BASE);
                ctx.lineTo(x + w - 0.5, HEAD);
                ctx.stroke();
            }
            ctx.strokeStyle = theme.line;
            ctx.beginPath();
            ctx.moveTo(nw, HEAD_BASE - 0.5);
            ctx.lineTo(W, HEAD_BASE - 0.5);
            ctx.stroke();
        }
        ctx.fillStyle = theme.head;
        ctx.fillRect(0, 0, nw, HEAD);
        ctx.strokeStyle = theme.line;
        ctx.beginPath();
        ctx.moveTo(0, HEAD - 0.5);
        ctx.lineTo(W, HEAD - 0.5);
        ctx.stroke();
    };

    /** Cell under the pointer (row -1 = header, col -1 = row numbers). */
    const hit = (ev: MouseEvent) => {
        syncHead();
        const rect = scroller.getBoundingClientRect();
        const px = ev.clientX - rect.left,
            py = ev.clientY - rect.top;
        const nw = numWidth();
        let col = -1,
            edge = false,
            colX = 0;
        if (px >= nw) {
            let x = nw - scroller.scrollLeft;
            visibleCols().forEach((c, i) => {
                const w = widthOf(c);
                if (px >= x && px < x + w) ((col = i), (colX = x), (edge = px > x + w - 5));
                x += w;
            });
        }
        const row = py < HEAD ? -1 : Math.floor((py - HEAD + scrollY()) / ROW);
        return { row, col, edge, px, py, colX };
    };

    const autofit = async (col: string) => {
        const ctx = canvas.getContext("2d")!;
        ctx.font = "12px ui-sans-serif, system-ui, sans-serif";
        const c = visibleCols().find((x) => x.name == col)!;
        const sample = await viewRun(`SELECT ${ident(col)} AS v FROM (${viewSql()} LIMIT 300) AS s`, 300);
        const w = Math.max(
            ctx.measureText(labelOf(col)).width + 44,
            ...sample.map((r) => ctx.measureText(fmt(r.v, c.type, state.formats[col])).width + PAD * 2 + 16),
        );
        state.widths[col] = Math.min(480, Math.ceil(w));
        layout();
    };

    // ------------------------------------------------------------ column menu

    const openMenu = (col: string, ev: MouseEvent) => {
        const rect = root.getBoundingClientRect();
        const f = state.filters[col];
        state.menu = {
            col,
            x: Math.max(4, Math.min(ev.clientX - rect.left - 20, rect.width - 330)),
            y: HEAD + 4,
            filter: typeof f == "string" ? f : "",
            from: f && typeof f != "string" && "from" in f ? f.from : undefined,
            to: f && typeof f != "string" && "to" in f ? f.to : undefined,
            label: state.labels[col] ?? "",
        };
        m.redraw();
    };
    const closeMenu = () => (state.menu = null);
    const loadValues = async (col: string) => {
        const r = await sqlRows(
            `SELECT CAST(${ident(col)} AS VARCHAR) AS v, count(*)::BIGINT AS n FROM ${detail("local")} AS d${where(false, col)} GROUP BY 1 ORDER BY 2 DESC LIMIT 300`,
        );
        if (state.menu?.col != col) return;
        const f = state.filters[col];
        state.menu.values = r.map((x) => ({ v: (x.v as string | null) ?? null, n: Number(x.n) }));
        state.menu.picked = new Set(f && typeof f != "string" && "in" in f ? f.in : state.menu.values.map((x) => x.v));
        m.redraw();
    };
    const setFilter = (col: string, f: Filter | undefined) => {
        if (f === undefined || !hasFilter(f)) delete state.filters[col];
        else state.filters[col] = f;
        refresh();
    };
    const sortBy = (col: string, dir: "ASC" | "DESC", add = false) => {
        const rest = state.sorts.filter((s) => s.col != col);
        state.sorts = add ? [...rest, { col, dir }] : [{ col, dir }];
        refresh();
    };

    // ------------------------------------------------------------ calculated columns

    /** a calculated column checked by DuckDB (its type), kept or replaced; returns an error to show */
    const keepFormula = async (
        name: string,
        text: string,
        index?: number,
        format?: string,
        quiet = false,
    ): Promise<string | void> => {
        try {
            const editing = index !== undefined ? state.computed[index]!.name : undefined;
            const at = index ?? state.computed.length;
            const all = [...baseCols().map((c) => c.name), ...state.computed.map((c) => c.name)];
            const f = parseFormula(`${name || `Column ${state.computed.length + 1}`} = ${text}`, all, name, editing);
            const before = namesBefore(at).filter((n) => n != editing);
            const expr = compile(f.ast, before, contextFor(at));
            const [d] = await sqlRows(`DESCRIBE SELECT ${expr} AS v FROM ${detail("local", at)} AS d LIMIT 1`);
            const next: Computed = {
                name: f.name,
                text: f.text,
                ast: f.ast,
                type: String(d?.column_type ?? "VARCHAR"),
            };
            const old = state.computed.slice();
            if (index === undefined) state.computed.push(next);
            else {
                state.computed[index] = next;
                // a renamed column: references in later formulas and grid state follow it
                if (editing && editing != next.name) {
                    for (const key of ["labels", "formats", "highlights", "widths"] as const)
                        if ((state as any)[key][editing] !== undefined) {
                            (state as any)[key][next.name] = (state as any)[key][editing];
                            delete (state as any)[key][editing];
                        }
                    state.sorts = state.sorts.map((s) => (s.col == editing ? { ...s, col: next.name } : s));
                }
            }
            // every later formula must still compile
            try {
                await sqlRows(`DESCRIBE SELECT * FROM ${detail("local")} AS d LIMIT 1`);
            } catch (e) {
                state.computed = old;
                throw e;
            }
            if (quiet) return;
            state.bar = null;
            if (format && ["number", "currency", "percent"].includes(format))
                state.formats[next.name] = { kind: format as Fmt["kind"] };
            layout();
            refresh();
        } catch (e) {
            return String((e as Error).message ?? e)
                .replace(/^.*?Error: /, "")
                .replace(/\n[\s\S]*/, "");
        }
    };
    const previewFormula = async (name: string, text: string, index?: number) => {
        try {
            const editing = index !== undefined ? state.computed[index]!.name : undefined;
            const at = index ?? state.computed.length;
            const f = parseFormula(
                `${name || "X"} = ${text}`,
                [...baseCols().map((c) => c.name), ...state.computed.map((c) => c.name)],
                name,
                editing,
            );
            const before = namesBefore(at).filter((n) => n != editing);
            const expr = compile(f.ast, before, contextFor(at));
            const r = await sqlRows(
                `SELECT ${expr} AS v FROM ${detail("local", at)} AS d ORDER BY ${ident(ROWNUM)} LIMIT 6`,
            );
            const [d] = await sqlRows(`DESCRIBE SELECT ${expr} AS v FROM ${detail("local", at)} AS d LIMIT 1`);
            const type = String(d?.column_type ?? "");
            return { type, values: r.map((x) => fmt(x.v, type)) };
        } catch (e) {
            return {
                error: String((e as Error).message ?? e)
                    .replace(/^.*?Error: /, "")
                    .replace(/\n[\s\S]*/, ""),
            };
        }
    };
    /** one-click calculations from a column's menu */
    const quick = (col: string, kind: string) => {
        const c = `[${col}]`,
            base = state.labels[col] ?? col;
        const spec: Record<string, [string, string]> = {
            pct: [`${base} % of total`, `PercentOfTotal(${c})`],
            running: [`${base} running total`, `CumulativeSum(${c})`],
            rank: [`${base} rank`, `Rank(${c}, "desc")`],
            diff: [`${base} change`, `${c} - Lag(${c})`],
            pctdiff: [`${base} % change`, `(${c} - Lag(${c})) / Lag(${c})`],
            moving: [`${base} 3-row avg`, `MovingAvg(${c}, 2)`],
        };
        const [name, text] = spec[kind]!;
        let n = name
                .replace(/[^\w %-]/g, " ")
                .replace(/\s+/g, " ")
                .trim(),
            k = 2;
        while (detailCols().some((x) => x.name.toLowerCase() == n.toLowerCase())) n = `${name} ${k++}`;
        closeMenu();
        keepFormula(n, text).then((err) => {
            if (err) $U.toast.open({ type: "error", message: err });
            else if (kind == "pct" || kind == "pctdiff") state.formats[n] = { kind: "percent", decimals: 1 };
        });
    };

    // ------------------------------------------------------------ column details

    const openDetails = async (col: string) => {
        closeMenu();
        state.details = { col };
        m.redraw();
        const type = typeOf(col),
            c = ident(col),
            // the column's details read the rows in the browser (in warehouse mode: the loaded ones)
            from = `(SELECT * FROM ${detail("local")} AS d${where(false)}) AS v`;
        const [s] = await sqlRows(
            `SELECT count(*)::BIGINT AS rows, count(${c})::BIGINT AS filled, approx_count_distinct(${c})::BIGINT AS distinct_values` +
                (isNum(type) || isDate(type) ? `, min(${c})::VARCHAR AS min, max(${c})::VARCHAR AS max` : "") +
                (isNum(type)
                    ? `, avg(${c})::DOUBLE AS mean, stddev_samp(${c})::DOUBLE AS stddev, quantile_cont(${c}, [0.05, 0.25, 0.5, 0.75, 0.95])::DOUBLE[] AS q, sum(${c})::DOUBLE AS total`
                    : "") +
                (isText(type) ? `, min(length(${c}))::BIGINT AS min_len, max(length(${c}))::BIGINT AS max_len` : "") +
                ` FROM ${from}`,
        );
        let dist: Array<{ label: string; n: number }> = [];
        if (isNum(type) || isDate(type)) {
            const e = isDate(type) ? `epoch(${c})` : `${c}::DOUBLE`;
            const h = await sqlRows(
                `WITH b AS (SELECT min(${e}) AS lo, max(${e}) AS hi FROM ${from}) SELECT least(14, floor((${e} - lo) / NULLIF((hi - lo) / 15, 0)))::INT AS k, min(${c})::VARCHAR AS lo, count(*)::BIGINT AS n FROM ${from}, b WHERE ${c} IS NOT NULL GROUP BY 1 ORDER BY 1`,
            );
            dist = h.map((r) => ({ label: String(r.lo ?? ""), n: Number(r.n) }));
        } else {
            const t = await sqlRows(
                `SELECT CAST(${c} AS VARCHAR) AS v, count(*)::BIGINT AS n FROM ${from} GROUP BY 1 ORDER BY 2 DESC LIMIT 10`,
            );
            dist = t.map((r) => ({ label: (r.v as string | null) ?? "null", n: Number(r.n) }));
        }
        const meta = state.computed.some((k) => k.name == col)
            ? undefined
            : await a.columnMeta?.(col).catch(() => undefined);
        // the catalog's data-quality rules, checked on these rows
        const checks: DetailData["checks"] = [];
        for (const r of meta?.rules ?? []) {
            try {
                if (r.pattern) {
                    const [x] = await sqlRows(
                        `SELECT count(*)::BIGINT AS bad FROM ${from} WHERE ${c} IS NOT NULL AND NOT regexp_full_match(CAST(${c} AS VARCHAR), ${sqlStr(r.pattern)})`,
                    );
                    checks.push({
                        label: `${r.label}: ${$L.l2664}`,
                        bad: Number(x?.bad ?? 0),
                        expr: `(${c} IS NULL OR regexp_full_match(CAST(${c} AS VARCHAR), ${sqlStr(r.pattern)}))`,
                        detail: r.pattern,
                    });
                }
                if (r.allowed?.length) {
                    const list = r.allowed.map(sqlStr).join(", ");
                    const [x] = await sqlRows(
                        `SELECT count(*)::BIGINT AS bad FROM ${from} WHERE ${c} IS NOT NULL AND CAST(${c} AS VARCHAR) NOT IN (${list})`,
                    );
                    checks.push({
                        label: `${r.label}: ${$L.l2665}`,
                        bad: Number(x?.bad ?? 0),
                        expr: `(${c} IS NULL OR CAST(${c} AS VARCHAR) IN (${list}))`,
                        detail: r.allowed.slice(0, 8).join(", "),
                    });
                }
                if (r.notNull || r.maxMissingPct !== undefined) {
                    const missing = Number(s?.rows ?? 0) - Number(s?.filled ?? 0),
                        pct = Number(s?.rows) ? (missing / Number(s?.rows)) * 100 : 0;
                    checks.push({
                        label: `${r.label}: ${$L.l2666}`,
                        bad: pct > (r.maxMissingPct ?? 0) ? missing : 0,
                        expr: `(${c} IS NOT NULL)`,
                        detail: `${pct.toFixed(1)}% ${$L.l2667} · ${$L.l2668} ${r.maxMissingPct ?? 0}%`,
                    });
                }
            } catch {
                /* a rule this result can't check */
            }
        }
        if (state.details?.col != col) return;
        state.details.data = { type, stats: s ?? {}, dist, meta, checks };
        m.redraw();
    };

    // ------------------------------------------------------------ lookups (another table, matched on a key)

    const sameFamily = (x: string, y: string) =>
        (isNum(x) && isNum(y)) || (isText(x) && isText(y)) || (isDate(x) && isDate(y));
    const openLookup = (col: string) => {
        closeMenu();
        state.aiPanel = null;
        const lp: LookupPanel = { col, search: "", chosen: new Set(), aggs: {} };
        state.lookupPanel = lp;
        a.lookupSources?.()
            .then((t) => ((lp.tables = t), m.redraw()))
            .catch(() => ((lp.tables = []), m.redraw()));
    };
    /** tables to look in, the likely ones first (a table named in the column: departure_airport → airport) */
    const lookupTables = () => {
        const lp = state.lookupPanel!,
            words = lp.col
                .toLowerCase()
                .split(/[^a-z0-9]+/)
                .filter((w) => w.length > 2);
        const all = lp.tables ?? [];
        const score = (t: { name: string }) => {
            const n = t.name.toLowerCase();
            return words.some((w) => n == w || n == w + "s" || n.replace(/s$/, "") == w)
                ? 3
                : words.some((w) => n.includes(w) || w.includes(n))
                  ? 1
                  : 0;
        };
        return (
            all
                .filter(
                    (t) => !lp.search || `${t.name} ${t.path ?? ""}`.toLowerCase().includes(lp.search.toLowerCase()),
                )
                // likely ones first; otherwise the order Explorer gives (the query's own schema first)
                .map((t, i) => ({ t, i, s: score(t) }))
                .sort((x, y) => y.s - x.s || x.i - y.i)
                .map((x) => x.t)
                .slice(0, 60)
                .map((t) => ({ ...t, likely: score(t) >= 3 }))
        );
    };
    const pickLookupTable = async (t: { id: string; name: string; path?: string }) => {
        const lp = state.lookupPanel!;
        lp.pick = t;
        lp.loading = true;
        lp.error = undefined;
        m.redraw();
        try {
            const loaded = await a.loadLookup!(t.id);
            if (state.lookupPanel != lp) return;
            lp.loaded = loaded;
            // the key: the column of theirs that holds most of our values
            const our = ident(lp.col),
                from = detail("local", 0);
            const ourType = baseCols().find((c) => c.name == lp.col)?.type ?? "";
            const cands = loaded.columns.slice(0, 40);
            const rates = await Promise.all(
                cands.map(async (c) => {
                    try {
                        const [r] = await sqlRows(
                            `SELECT count(*)::BIGINT AS n, count(l.v)::BIGINT AS m FROM (SELECT DISTINCT ${keyText(our)} AS v FROM ${from} AS d WHERE ${our} IS NOT NULL LIMIT 5000) AS o LEFT JOIN (SELECT DISTINCT ${keyText(ident(c.name))} AS v FROM ${ident(loaded.table)}) AS l ON o.v = l.v`,
                        );
                        return { name: c.name, type: c.type, rate: Number(r?.n) ? Number(r?.m) / Number(r?.n) : 0 };
                    } catch {
                        return { name: c.name, type: c.type, rate: 0 };
                    }
                }),
            );
            lp.matches = rates.sort(
                (x, y) => y.rate - x.rate || Number(sameFamily(y.type, ourType)) - Number(sameFamily(x.type, ourType)),
            );
            lp.loading = false;
            await chooseLookupKey(
                lp.matches[0]?.rate
                    ? lp.matches[0].name
                    : (lp.matches.find((x) => /(^|_)(id|code|key)$/i.test(x.name))?.name ?? lp.matches[0]?.name),
            );
        } catch (e) {
            lp.loading = false;
            lp.error = String((e as Error).message ?? e);
        }
        m.redraw();
    };
    const chooseLookupKey = async (key?: string) => {
        const lp = state.lookupPanel;
        if (!lp?.loaded || !key) return;
        lp.theirKey = key;
        const t = ident(lp.loaded.table),
            k = ident(key);
        const [u] = await sqlRows(`SELECT (count(${k}) = count(DISTINCT ${k}))::BOOLEAN AS u FROM ${t}`);
        lp.unique = !!u?.u;
        // columns to bring: the useful ones (not the key), ticked when few
        if (!lp.chosen.size)
            lp.loaded.columns
                .filter((c) => c.name != key && !baseCols().some((b) => b.name.toLowerCase() == c.name.toLowerCase()))
                .slice(0, 3)
                .forEach((c) => lp.chosen.add(c.name));
        for (const c of lp.loaded.columns) lp.aggs[c.name] = lp.unique ? "value" : isNum(c.type) ? "sum" : "count";
        const [p] = await sqlRows(
            `SELECT count(*)::BIGINT AS total, count(CASE WHEN ${keyText(ident(lp.col))} IN (SELECT ${keyText(k)} FROM ${t}) THEN 1 END)::BIGINT AS matched FROM ${detail("local", 0)} AS d`,
        );
        lp.preview = { matched: Number(p?.matched ?? 0), total: Number(p?.total ?? 0) };
        m.redraw();
    };
    const addLookup = () => {
        const lp = state.lookupPanel!;
        if (!lp.loaded || !lp.theirKey || !lp.chosen.size) return;
        const ourType = baseCols().find((c) => c.name == lp.col)?.type ?? "",
            theirType = lp.loaded.columns.find((c) => c.name == lp.theirKey)?.type ?? "";
        const taken = new Set(detailCols().map((c) => c.name.toLowerCase()));
        const cols = lp.loaded.columns
            .filter((c) => lp.chosen.has(c.name))
            .map((c) => {
                const agg = lp.aggs[c.name] ?? "value";
                let as = agg == "value" ? c.name : `${c.name} ${AGG_LABEL[agg as Agg]?.toLowerCase() ?? agg}`;
                if (taken.has(as.toLowerCase())) as = `${lp.pick!.name} ${as}`;
                for (let n = 2; taken.has(as.toLowerCase()); n++) as = `${as} ${n}`;
                taken.add(as.toLowerCase());
                return { name: c.name, as, agg, type: c.type };
            });
        state.lookups.push({
            label: lp.pick!.name,
            sourceId: lp.pick!.id,
            table: lp.loaded.table,
            path: lp.loaded.path,
            ourKey: lp.col,
            theirKey: lp.theirKey,
            cast: !sameFamily(ourType, theirType),
            cols,
        });
        state.lookupPanel = null;
        layout();
        refresh();
    };
    const removeLookup = async (i: number) => {
        const old = state.lookups.slice();
        state.lookups.splice(i, 1);
        try {
            await sqlRows(`DESCRIBE SELECT * FROM ${detail("local")} AS d LIMIT 1`);
        } catch {
            state.lookups = old;
            return $U.toast.open({ type: "error", message: $L.l2738 });
        }
        // groupings and sorts on its columns go with it
        state.group.by = grouped();
        state.sorts = state.sorts.filter((x) => detailCols().some((c) => c.name == x.col));
        layout();
        refresh();
    };

    // ------------------------------------------------------------ AI columns (a prompt answered per distinct value)

    const openAi = (col: string) => {
        closeMenu();
        state.lookupPanel = null;
        state.aiPanel = { col, name: `${col} (AI)`, prompt: "", kind: "category", categories: "" };
    };
    const aiCategories = (ap: AiPanel) =>
        ap.kind == "category"
            ? ap.categories
                  .split(",")
                  .map((c) => c.trim())
                  .filter(Boolean)
            : undefined;
    /** the column's distinct values, most frequent first (at most AI_MAX) */
    const aiValues = async (ap: AiPanel) => {
        const c = ident(ap.col);
        const [n] = await sqlRows(
            `SELECT count(DISTINCT CAST(${c} AS VARCHAR))::BIGINT AS n FROM ${detail("local", 0)} AS d WHERE ${c} IS NOT NULL`,
        );
        const r = await sqlRows(
            `SELECT CAST(${c} AS VARCHAR) AS v, count(*) AS n FROM ${detail("local", 0)} AS d WHERE ${c} IS NOT NULL GROUP BY 1 ORDER BY 2 DESC LIMIT ${AI_MAX}`,
        );
        ap.distinct = Number(n?.n ?? 0);
        ap.values = r.map((x) => String(x.v));
    };
    const aiSample = async () => {
        const ap = state.aiPanel!;
        if (!ap.prompt.trim() || ap.busy) return;
        ap.busy = true;
        ap.error = undefined;
        ap.sample = undefined;
        m.redraw();
        try {
            await aiValues(ap);
            const values = ap.values!.slice(0, 20);
            const r = await a.aiColumn!({ prompt: ap.prompt, kind: ap.kind, categories: aiCategories(ap), values });
            ap.sample = values.map((v, i) => ({ v, a: r.answers[i] ?? null }));
            ap.sampleCost = r.costUsd ?? null;
            ap.model = r.model;
        } catch (e) {
            ap.error = String((e as Error).message ?? e);
        }
        ap.busy = false;
        m.redraw();
    };
    const aiRun = async () => {
        const ap = state.aiPanel!;
        if (!ap.values || !ap.sample || ap.running) return;
        const answers = new Map<string, unknown>(ap.sample.map((x) => [x.v, x.a]));
        const rest = ap.values.filter((v) => !answers.has(v));
        ap.running = { done: answers.size, total: ap.values.length, cost: ap.sampleCost ?? 0 };
        ap.cancel = false;
        ap.error = undefined;
        m.redraw();
        try {
            for (let i = 0; i < rest.length && !ap.cancel; i += AI_BATCH) {
                const batch = rest.slice(i, i + AI_BATCH);
                const r = await a.aiColumn!({
                    prompt: ap.prompt,
                    kind: ap.kind,
                    categories: aiCategories(ap),
                    values: batch,
                });
                batch.forEach((v, j) => answers.set(v, r.answers[j] ?? null));
                ap.running.done = answers.size;
                ap.running.cost += r.costUsd ?? 0;
                m.redraw();
            }
            // the answers become a small DuckDB table the grid joins on the value
            const table = `ai_${String(a.table).replace(/\W/g, "_")}_${state.aiCols.length + 1}_${Date.now() % 100000}`;
            const c = await conn();
            await c.query(`CREATE OR REPLACE TABLE ${ident(table)} (k VARCHAR, v VARCHAR)`);
            const rows = [...answers].map(
                ([k, v]) => `(${sqlStr(k)}, ${v === null || v === undefined ? "NULL" : sqlStr(String(v))})`,
            );
            for (let i = 0; i < rows.length; i += 500)
                await c.query(`INSERT INTO ${ident(table)} VALUES ${rows.slice(i, i + 500).join(", ")}`);
            let name = ap.name.trim() || `${ap.col} (AI)`;
            for (let n = 2; detailCols().some((x) => x.name.toLowerCase() == name.toLowerCase()); n++)
                name = `${ap.name.trim()} ${n}`;
            state.aiCols.push({ name, from: ap.col, table, kind: ap.kind, answers, prompt: ap.prompt });
            $U.toast.open({
                type: "success",
                message: `${name}: ${answers.size.toLocaleString()} ${$L.l2739}${ap.running.cost ? ` · ${money(ap.running.cost)}` : ""}${ap.cancel ? ` · ${$L.l2740}` : ""}`,
            });
            state.aiPanel = null;
            layout();
            refresh();
        } catch (e) {
            ap.error = String((e as Error).message ?? e);
            ap.running = undefined;
        }
        m.redraw();
    };
    const removeAi = async (i: number) => {
        const old = state.aiCols.slice();
        state.aiCols.splice(i, 1);
        try {
            await sqlRows(`DESCRIBE SELECT * FROM ${detail("local")} AS d LIMIT 1`);
        } catch {
            state.aiCols = old;
            return $U.toast.open({ type: "error", message: $L.l2741 });
        }
        layout();
        refresh();
    };

    // ------------------------------------------------------------ copy, export, save

    const copySelection = async () => {
        const s = state.sel;
        if (!s) return;
        const cols = visibleCols().slice(Math.min(s.c1, s.c2), Math.max(s.c1, s.c2) + 1);
        const r1 = Math.min(s.r1, s.r2),
            n = Math.min(Math.abs(s.r2 - s.r1) + 1, 100_000);
        const data = await viewRun(`${viewSql()} LIMIT ${n} OFFSET ${r1}`, n);
        const tsv = [
            cols.map((c) => labelOf(c.name)).join("\t"),
            ...data.map((r) =>
                cols.map((c) => fmt(r[c.name], c.type, state.formats[c.name]).replace(/[\t\n]/g, " ")).join("\t"),
            ),
        ].join("\n");
        await navigator.clipboard.writeText(tsv).catch(() => undefined);
        $U.toast.open({ type: "success", message: `${$L.l2495} ${data.length.toLocaleString()} × ${cols.length}` });
    };

    /**
     * The grid's steps as one SELECT over __vp_source__ (sort is left out: views and tables have no order). A grouped
     * grid saves its groups (one row per group, no subtotal rows).
     */
    const transformSql = (withOrder = false) => {
        const g = grouped();
        // Apply to query (withOrder): the grid's sort goes into the SQL too, by the output names (a query has an order)
        const order = (names: Map<string, string>) => {
            const by = state.sorts.filter((x) => names.has(x.col)).map((x) => `${ident(names.get(x.col)!)} ${x.dir}`);
            return withOrder && by.length ? ` ORDER BY ${by.join(", ")}` : "";
        };
        if (g.length)
            return `SELECT ${[
                ...g.map((x) => `${ident(x)} AS ${ident(state.labels[x] ?? x)}`),
                ...measures().map((c) => `${AGG_SQL[aggOf(c.name)](ident(c.name))} AS ${ident(labelOf(c.name))}`),
                `COUNT(*) AS ${ident("row_count")}`,
            ].join(", ")} FROM ${detail("save")} AS t${where(true)} GROUP BY ${g.map(ident).join(", ")}${order(
                new Map([
                    ...g.map((x) => [x, state.labels[x] ?? x] as [string, string]),
                    ...measures().map((c) => [c.name, labelOf(c.name)] as [string, string]),
                ]),
            )}`;
        return `SELECT ${visibleCols()
            .map((c) => `${ident(c.name)}${state.labels[c.name] ? ` AS ${ident(state.labels[c.name]!)}` : ""}`)
            .join(", ")} FROM ${detail("save")} AS t${where(true)}${order(
            new Map(visibleCols().map((c) => [c.name, state.labels[c.name] ?? c.name] as [string, string])),
        )}`;
    };
    const stepsSummary = () => {
        const nf = Object.values(state.filters).filter(hasFilter).length;
        return [
            state.computed.length ? `${state.computed.length} ${$L.l2507}` : "",
            state.lookups.length ? `${state.lookups.length} ${$L.l2742}` : "",
            state.aiCols.length ? `${state.aiCols.length} ${$L.l2743}` : "",
            nf ? `${nf} ${nf == 1 ? $L.l6209 : $L.l2508}` : "",
            state.search.trim() ? `${$L.l2490.toLowerCase()} "${state.search.trim()}"` : "",
            state.hidden.size ? `${state.hidden.size} ${$L.l2491}` : "",
            grouped().length ? `${$L.l2669} ${grouped().join(", ")}` : "",
        ]
            .filter(Boolean)
            .join(" · ");
    };
    /** the rows as shown: visible columns under their labels */
    const shownSql = (limit = "") =>
        `SELECT ${visibleCols()
            .map((x) => `${ident(x.name)} AS ${ident(labelOf(x.name))}`)
            .join(", ")} FROM (${viewSql()}) AS s${limit}`;

    /** The rows as shown, as an Arrow IPC stream (for a WorkIQ workbook). */
    const exportArrow = async () => {
        const c = await conn();
        const t = await c.query(shownSql(" LIMIT 1048575"));
        const { tableToIPC } = await import("apache-arrow");
        return tableToIPC(t as any, "stream");
    };

    const exportCsv = async () => {
        const c = await conn();
        const db = await (await import("@elements/DataGrid/duck")).duck();
        const file = `${a.table}.csv`;
        await c.query(`COPY (${shownSql()}) TO '${file}' (HEADER, DELIMITER ',')`);
        const buf = await db.copyFileToBuffer(file);
        await db.dropFile(file);
        const url = URL.createObjectURL(new Blob([buf as unknown as BlobPart], { type: "text/csv" }));
        const link = Object.assign(document.createElement("a"), { href: url, download: "query-result.csv" });
        link.click();
        setTimeout(() => URL.revokeObjectURL(url), 5000);
    };

    const onKey = (ev: KeyboardEvent) => {
        const s = state.sel;
        if (!s) return;
        if ((ev.metaKey || ev.ctrlKey) && ev.key == "c") return (ev.preventDefault(), copySelection());
        const moves: Record<string, [number, number]> = {
            ArrowUp: [-1, 0],
            ArrowDown: [1, 0],
            ArrowLeft: [0, -1],
            ArrowRight: [0, 1],
        };
        const mv = moves[ev.key];
        if (!mv) return;
        ev.preventDefault();
        const r = Math.max(0, Math.min(state.count - 1, s.r2 + mv[0])),
            c = Math.max(0, Math.min(visibleCols().length - 1, s.c2 + mv[1]));
        state.sel = ev.shiftKey ? { ...s, r2: r, c2: c } : { r1: r, c1: c, r2: r, c2: c };
        // keep the active cell in view
        const top = r * ROW,
            view = scroller.clientHeight - HEAD;
        if (top < scrollY()) scroller.scrollTop = top / scale();
        else if (top + ROW > scrollY() + view) scroller.scrollTop = (top + ROW - view) / scale();
        draw();
    };

    /** formats handed over by Apply to query to the run it starts (that run's new columns reset the grid) */
    let carryFormats: Record<string, Fmt> | null = null;
    const reset = () => {
        state.remote = false;
        state.computed = [];
        state.lookups = [];
        state.aiCols = [];
        state.lookupPanel = null;
        state.aiPanel = null;
        state.hidden.clear();
        state.sorts = [];
        state.filters = {};
        state.search = "";
        state.sel = null;
        state.labels = {};
        state.formats = {};
        state.casts = {};
        state.highlights = {};
        state.group = { by: [], aggs: {}, collapsed: new Set() };
        state.details = null;
        state.bar = null;
        state.menu = null;
    };

    // ------------------------------------------------------------ views

    const menuView = () => {
        const mn = state.menu!,
            col = mn.col,
            type = typeOf(col),
            isMeasure = grouped().length > 0 && !grouped().includes(col) && col != COUNT,
            detailCol = detailCols().some((c) => c.name == col),
            calc = state.computed.findIndex((k) => k.name == col),
            fmtNow = state.formats[col] ?? { kind: "auto" },
            hl = state.highlights[col];
        const pickAll = (on: boolean) => (mn.picked = new Set(on ? (mn.values ?? []).map((x) => x.v) : []));
        return (
            <div
                data-grid-menu
                style={{ left: `${mn.x}px`, top: `${mn.y + 40}px` }}
                onmousedown={(e: Event) => e.stopPropagation()}
            >
                <header>
                    <b>{labelOf(col)}</b>
                    <small>{type.toLowerCase()}</small>
                    <button type="button" onclick={closeMenu}>
                        ×
                    </button>
                </header>
                <section data-menu-row>
                    <button type="button" onclick={() => (sortBy(col, "ASC"), closeMenu())}>
                        ▲ {$L.l2496}
                    </button>
                    <button type="button" onclick={() => (sortBy(col, "DESC"), closeMenu())}>
                        ▼ {$L.l2497}
                    </button>
                    {state.sorts.length > 0 && !state.sorts.some((s) => s.col == col) && (
                        <button type="button" title={$L.l2670} onclick={() => (sortBy(col, "ASC", true), closeMenu())}>
                            {$L.l2671} ▲
                        </button>
                    )}
                </section>
                {/* filter */}
                {detailCol && (
                    <section>
                        <h6>{$L.l2672}</h6>
                        {isDate(type) ? (
                            <div data-menu-row>
                                <input
                                    type="date"
                                    value={mn.from ?? ""}
                                    oninput={(e: Event) =>
                                        (mn.from = (e.target as HTMLInputElement).value || undefined)
                                    }
                                />
                                <span>→</span>
                                <input
                                    type="date"
                                    value={mn.to ?? ""}
                                    oninput={(e: Event) => (mn.to = (e.target as HTMLInputElement).value || undefined)}
                                />
                                <button
                                    type="button"
                                    onclick={() => (setFilter(col, { from: mn.from, to: mn.to }), closeMenu())}
                                >
                                    {$L.l2500}
                                </button>
                            </div>
                        ) : (
                            <input
                                placeholder={isNum(type) ? $L.l2498 : $L.l2499}
                                value={mn.filter}
                                oncreate={({ dom }) => (dom as HTMLInputElement).focus()}
                                oninput={(e: Event) => (mn.filter = (e.target as HTMLInputElement).value)}
                                onkeydown={(e: KeyboardEvent) => {
                                    if (e.key == "Enter") (setFilter(col, mn.filter), closeMenu());
                                    if (e.key == "Escape") closeMenu();
                                }}
                            />
                        )}
                        {!isNum(type) && !isDate(type) && (
                            <details
                                data-menu-values
                                ontoggle={(e: Event) =>
                                    (e.target as HTMLDetailsElement).open && !mn.values && loadValues(col)
                                }
                            >
                                <summary>{$L.l2673}</summary>
                                {!mn.values ? (
                                    <small>…</small>
                                ) : (
                                    <>
                                        <div data-menu-row>
                                            <input
                                                placeholder={$L.l2674}
                                                value={mn.valueSearch ?? ""}
                                                oninput={(e: Event) =>
                                                    (mn.valueSearch = (e.target as HTMLInputElement).value)
                                                }
                                            />
                                            <button type="button" onclick={() => pickAll(true)}>
                                                {$L.l2675}
                                            </button>
                                            <button type="button" onclick={() => pickAll(false)}>
                                                {$L.l2676}
                                            </button>
                                        </div>
                                        <ul>
                                            {mn.values
                                                .filter(
                                                    (x) =>
                                                        !mn.valueSearch ||
                                                        String(x.v ?? "null")
                                                            .toLowerCase()
                                                            .includes(mn.valueSearch.toLowerCase()),
                                                )
                                                .slice(0, 150)
                                                .map((x) => (
                                                    <li>
                                                        <label>
                                                            <input
                                                                type="checkbox"
                                                                checked={mn.picked?.has(x.v)}
                                                                onchange={() =>
                                                                    mn.picked!.has(x.v)
                                                                        ? mn.picked!.delete(x.v)
                                                                        : mn.picked!.add(x.v)
                                                                }
                                                            />
                                                            <span>{x.v ?? "null"}</span>
                                                            <small>{x.n.toLocaleString()}</small>
                                                        </label>
                                                    </li>
                                                ))}
                                        </ul>
                                    </>
                                )}
                            </details>
                        )}
                        <div data-menu-row>
                            <button
                                type="button"
                                class="vp:text-primary"
                                onclick={() => {
                                    if (mn.values && mn.picked && mn.picked.size != mn.values.length)
                                        setFilter(col, { in: [...mn.picked] });
                                    else if (isDate(type)) setFilter(col, { from: mn.from, to: mn.to });
                                    else setFilter(col, mn.filter);
                                    closeMenu();
                                }}
                            >
                                {$L.l2500}
                            </button>
                            {hasFilter(state.filters[col]) && (
                                <button type="button" onclick={() => (setFilter(col, undefined), closeMenu())}>
                                    {$L.l2677}
                                </button>
                            )}
                        </div>
                    </section>
                )}
                {/* one-click calculations */}
                {isNum(type) && detailCol && !grouped().length && (
                    <section>
                        <h6>{$L.l2678}</h6>
                        <div data-menu-chips>
                            <button type="button" onclick={() => quick(col, "pct")}>
                                {$L.l2679}
                            </button>
                            <button type="button" onclick={() => quick(col, "running")}>
                                {$L.l2680}
                            </button>
                            <button type="button" onclick={() => quick(col, "rank")}>
                                {$L.l2681}
                            </button>
                            <button type="button" onclick={() => quick(col, "diff")}>
                                {$L.l2682}
                            </button>
                            <button type="button" onclick={() => quick(col, "pctdiff")}>
                                {$L.l2683}
                            </button>
                            <button type="button" onclick={() => quick(col, "moving")}>
                                {$L.l2684}
                            </button>
                        </div>
                    </section>
                )}
                {isMeasure && (
                    <section>
                        <h6>{$L.l2685}</h6>
                        <div data-menu-chips>
                            {(Object.keys(AGG_LABEL) as Array<Agg>).map((k) => (
                                <button
                                    type="button"
                                    data-active={aggOf(col) == k}
                                    onclick={() => ((state.group.aggs[col] = k), refresh())}
                                >
                                    {AGG_LABEL[k]}
                                </button>
                            ))}
                        </div>
                    </section>
                )}
                {/* format and highlight */}
                <section>
                    <h6>{$L.l2686}</h6>
                    <div data-menu-row>
                        <select
                            onchange={(e: Event) => {
                                const kind = (e.target as HTMLSelectElement).value as Fmt["kind"];
                                state.formats[col] = { ...fmtNow, kind };
                                draw();
                            }}
                        >
                            {(isDate(type)
                                ? ["auto", "date"]
                                : isNum(type)
                                  ? ["auto", "number", "currency", "percent"]
                                  : ["auto"]
                            ).map((k) => (
                                <option value={k} selected={fmtNow.kind == k}>
                                    {
                                        {
                                            auto: $L.l2687,
                                            number: $L.l2688,
                                            currency: $L.l2689,
                                            percent: $L.l2690,
                                            date: $L.l2691,
                                        }[k]
                                    }
                                </option>
                            ))}
                        </select>
                        {["number", "currency", "percent"].includes(fmtNow.kind) && (
                            <select
                                onchange={(e: Event) => (
                                    (state.formats[col] = {
                                        ...fmtNow,
                                        decimals: Number((e.target as HTMLSelectElement).value),
                                    }),
                                    draw()
                                )}
                            >
                                {[0, 1, 2, 3, 4].map((d) => (
                                    <option
                                        value={d}
                                        selected={
                                            (fmtNow.decimals ??
                                                (fmtNow.kind == "number" ? 0 : fmtNow.kind == "percent" ? 1 : 2)) == d
                                        }
                                    >
                                        {d} {$L.l2692}
                                    </option>
                                ))}
                            </select>
                        )}
                        {fmtNow.kind == "date" && (
                            <select
                                onchange={(e: Event) => (
                                    (state.formats[col] = { ...fmtNow, date: (e.target as HTMLSelectElement).value }),
                                    draw()
                                )}
                            >
                                {["YYYY-MM-DD", "MMM D, YYYY", "MMM YYYY", "Q YYYY", "YYYY", "YYYY-MM-DD HH:mm"].map(
                                    (d) => (
                                        <option value={d} selected={(fmtNow.date ?? "YYYY-MM-DD") == d}>
                                            {d}
                                        </option>
                                    ),
                                )}
                            </select>
                        )}
                    </div>
                    <div data-menu-row>
                        <select
                            onchange={(e: Event) => {
                                const kind = (e.target as HTMLSelectElement).value;
                                if (kind == "none") delete state.highlights[col];
                                else
                                    state.highlights[col] = {
                                        ...(hl ?? {}),
                                        kind: kind as Highlight["kind"],
                                        op: hl?.op ?? ">",
                                        color: hl?.color,
                                    };
                                refresh();
                            }}
                        >
                            <option value="none" selected={!hl}>
                                {$L.l2693}
                            </option>
                            {isNum(type) && (
                                <option value="scale" selected={hl?.kind == "scale"}>
                                    {$L.l2694}
                                </option>
                            )}
                            {isNum(type) && (
                                <option value="bars" selected={hl?.kind == "bars"}>
                                    {$L.l2695}
                                </option>
                            )}
                            <option value="rule" selected={hl?.kind == "rule"}>
                                {$L.l2696}
                            </option>
                        </select>
                        {hl && (
                            <select
                                onchange={(e: Event) => ((hl.color = (e.target as HTMLSelectElement).value), draw())}
                            >
                                {Object.keys(COLORS).map((c) => (
                                    <option
                                        value={c}
                                        selected={(hl.color ?? (hl.kind == "rule" ? "amber" : "blue")) == c}
                                    >
                                        {c}
                                    </option>
                                ))}
                            </select>
                        )}
                    </div>
                    {hl?.kind == "rule" && (
                        <div data-menu-row>
                            <select onchange={(e: Event) => ((hl.op = (e.target as HTMLSelectElement).value), draw())}>
                                {(isNum(type)
                                    ? [">", ">=", "<", "<=", "=", "!=", "empty"]
                                    : ["contains", "=", "!=", "empty"]
                                ).map((o) => (
                                    <option value={o} selected={hl.op == o}>
                                        {o}
                                    </option>
                                ))}
                            </select>
                            <input
                                value={hl.value ?? ""}
                                oninput={(e: Event) => ((hl.value = (e.target as HTMLInputElement).value), draw())}
                            />
                        </div>
                    )}
                </section>
                {/* rename, type */}
                <section>
                    <h6>{$L.l2697}</h6>
                    <div data-menu-row>
                        <input
                            placeholder={$L.l2698}
                            value={mn.label}
                            oninput={(e: Event) => (mn.label = (e.target as HTMLInputElement).value)}
                            onkeydown={(e: KeyboardEvent) => {
                                if (e.key == "Enter") {
                                    mn.label.trim() ? (state.labels[col] = mn.label.trim()) : delete state.labels[col];
                                    draw();
                                }
                            }}
                            onblur={() => {
                                mn.label.trim() ? (state.labels[col] = mn.label.trim()) : delete state.labels[col];
                                draw();
                            }}
                        />
                        {a.columns.some((c) => c.name == col) && (
                            <select
                                title={$L.l2699}
                                onchange={(e: Event) => {
                                    const v = (e.target as HTMLSelectElement).value;
                                    v ? (state.casts[col] = v) : delete state.casts[col];
                                    refresh();
                                }}
                            >
                                <option value="" selected={!state.casts[col]}>
                                    {$L.l2700}: {(a.columns.find((c) => c.name == col)?.type ?? "").toLowerCase()}
                                </option>
                                {CASTS.map((t) => (
                                    <option value={t} selected={state.casts[col] == t}>
                                        → {t.toLowerCase()}
                                    </option>
                                ))}
                            </select>
                        )}
                    </div>
                </section>
                <section data-menu-row>
                    {detailCol && !grouped().includes(col) && grouped().length < 3 && (
                        <button
                            type="button"
                            onclick={() => {
                                state.group.by.push(col);
                                state.sorts = [];
                                closeMenu();
                                layout();
                                refresh();
                            }}
                        >
                            <i class="vp:i-[solar--layers-minimalistic-linear]" /> {$L.l2701}
                        </button>
                    )}
                    {grouped().includes(col) && (
                        <button
                            type="button"
                            onclick={() => {
                                state.group.by = state.group.by.filter((g) => g != col);
                                state.group.collapsed.clear();
                                closeMenu();
                                layout();
                                refresh();
                            }}
                        >
                            {$L.l2702}
                        </button>
                    )}
                    {baseCols().some((c) => c.name == col) && a.loadLookup && (
                        <button type="button" onclick={() => openLookup(col)}>
                            <i class="vp:i-[solar--link-round-angle-linear]" /> {$L.l2744}
                        </button>
                    )}
                    {baseCols().some((c) => c.name == col) && a.aiColumn && !isNum(type) && (
                        <button type="button" onclick={() => openAi(col)}>
                            <i class="vp:i-[solar--magic-stick-3-linear]" /> {$L.l2745}
                        </button>
                    )}
                    {detailCol && (
                        <button type="button" onclick={() => openDetails(col)}>
                            <i class="vp:i-[solar--chart-square-linear]" /> {$L.l2703}
                        </button>
                    )}
                    {calc >= 0 && (
                        <button
                            type="button"
                            onclick={() => (
                                (state.bar = { index: calc, name: col, text: state.computed[calc]!.text }),
                                closeMenu()
                            )}
                        >
                            ƒ {$L.l2704}
                        </button>
                    )}
                    {!grouped().includes(col) && (
                        <button type="button" onclick={() => (state.hidden.add(col), closeMenu(), layout(), refresh())}>
                            {$L.l2502}
                        </button>
                    )}
                </section>
            </div>
        );
    };

    const detailsView = () => {
        const d = state.details!,
            data = d.data,
            st = data?.stats ?? {},
            rows = Number(st.rows ?? 0),
            filled = Number(st.filled ?? 0),
            maxN = Math.max(1, ...(data?.dist ?? []).map((x) => x.n)),
            f = (v: unknown) =>
                fmt(
                    typeof v == "string" && /^-?\d+(\.\d+)?(e[+-]?\d+)?$/i.test(v) ? Number(v) : v,
                    data?.type ?? "",
                    state.formats[d.col],
                );
        // DuckDB hands a list back as an Arrow vector
        const q = st.q ? (Array.from(st.q as Iterable<number>) as Array<number>) : [];
        return (
            <aside data-grid-details onmousedown={(e: Event) => e.stopPropagation()}>
                <header>
                    <div>
                        <b>{labelOf(d.col)}</b>
                        <small>{(data?.type ?? typeOf(d.col)).toLowerCase()}</small>
                    </div>
                    <button type="button" onclick={() => (state.details = null)}>
                        ×
                    </button>
                </header>
                {!data ? (
                    <p data-details-loading>{$L.l2705}</p>
                ) : (
                    <>
                        {data.meta && (data.meta.description || data.meta.classification) && (
                            <section data-details-meaning>
                                <h6>{$L.l2706}</h6>
                                {data.meta.description && <p>{data.meta.description}</p>}
                                <div>
                                    {data.meta.classification && <span>{data.meta.classification}</span>}
                                    {data.meta.sensitivity && (
                                        <span data-sensitivity={data.meta.sensitivity}>{data.meta.sensitivity}</span>
                                    )}
                                    {data.meta.table && (
                                        <span title={$L.l2707}>
                                            <i class="vp:i-[solar--database-linear]" /> {data.meta.table}.
                                            {data.meta.column}
                                        </span>
                                    )}
                                </div>
                            </section>
                        )}
                        <section>
                            <h6>{$L.l2708}</h6>
                            <dl>
                                <dt>{$L.l2661}</dt>
                                <dd>{rows.toLocaleString()}</dd>
                                <dt>{$L.l2709}</dt>
                                <dd>
                                    {(rows - filled).toLocaleString()}{" "}
                                    <small>({rows ? (((rows - filled) / rows) * 100).toFixed(1) : 0}%)</small>
                                </dd>
                                <dt>{$L.l2658}</dt>
                                <dd>{Number(st.distinct_values ?? 0).toLocaleString()}</dd>
                                {st.min !== undefined && (
                                    <>
                                        <dt>{$L.l2655}</dt>
                                        <dd>{f(st.min)}</dd>
                                        <dt>{$L.l2656}</dt>
                                        <dd>{f(st.max)}</dd>
                                    </>
                                )}
                                {st.mean !== undefined && (
                                    <>
                                        <dt>{$L.l2653}</dt>
                                        <dd>{f(st.total)}</dd>
                                        <dt>{$L.l2710}</dt>
                                        <dd>{f(st.mean)}</dd>
                                        <dt>{$L.l2711}</dt>
                                        <dd>{f(st.stddev)}</dd>
                                        <dt>{$L.l2712}</dt>
                                        <dd data-details-pct>
                                            {["5", "25", "50", "75", "95"].map((p, i) => (
                                                <span>
                                                    <small>p{p}</small> {f(q[i])}
                                                </span>
                                            ))}
                                        </dd>
                                    </>
                                )}
                                {st.min_len !== undefined && (
                                    <>
                                        <dt>{$L.l2713}</dt>
                                        <dd>
                                            {String(st.min_len)}–{String(st.max_len)} {$L.l2714}
                                        </dd>
                                    </>
                                )}
                            </dl>
                        </section>
                        <section>
                            <h6>{isNum(data.type) || isDate(data.type) ? $L.l2715 : $L.l2716}</h6>
                            <ul data-details-dist data-histogram={isNum(data.type) || isDate(data.type)}>
                                {data.dist.map((x) => (
                                    <li
                                        title={`${x.label}: ${x.n.toLocaleString()}`}
                                        onclick={() =>
                                            !isNum(data.type) &&
                                            !isDate(data.type) &&
                                            (setFilter(d.col, { in: [x.label == "null" ? null : x.label] }), undefined)
                                        }
                                    >
                                        <span>{isNum(data.type) || isDate(data.type) ? f(x.label) : x.label}</span>
                                        <i style={{ width: `${Math.max(2, (x.n / maxN) * 100)}%` }} />
                                        <small>{x.n.toLocaleString()}</small>
                                    </li>
                                ))}
                            </ul>
                        </section>
                        {data.checks.length > 0 && (
                            <section data-details-checks>
                                <h6>{$L.l2717}</h6>
                                {data.checks.map((c) => (
                                    <div data-check-ok={c.bad == 0}>
                                        <i
                                            class={
                                                c.bad == 0
                                                    ? "vp:i-[solar--check-circle-linear]"
                                                    : "vp:i-[solar--danger-triangle-linear]"
                                            }
                                        />
                                        <span>
                                            <b>{c.label}</b>
                                            <small>{c.detail}</small>
                                        </span>
                                        {c.bad > 0 ? (
                                            <button
                                                type="button"
                                                title={$L.l2718}
                                                onclick={() =>
                                                    setFilter(d.col, { expr: `NOT ${c.expr}`, label: c.label })
                                                }
                                            >
                                                {c.bad.toLocaleString()} {$L.l2719}
                                            </button>
                                        ) : (
                                            <small>{$L.l2720}</small>
                                        )}
                                    </div>
                                ))}
                            </section>
                        )}
                    </>
                )}
            </aside>
        );
    };

    const lookupPanelView = () => {
        const lp = state.lookupPanel!;
        const pct = (x: number) => `${Math.round(x * 100)}%`;
        return (
            <div data-grid-side-panel onmousedown={(e: Event) => e.stopPropagation()}>
                <header>
                    <b>
                        <i class="vp:i-[solar--link-round-angle-linear]" /> {$L.l2744} · {lp.col}
                    </b>
                    <button type="button" onclick={() => (state.lookupPanel = null)}>
                        ×
                    </button>
                </header>
                {!lp.pick ? (
                    <section>
                        <h6>{$L.l2746}</h6>
                        <input
                            placeholder={$L.l2519}
                            value={lp.search}
                            oninput={(e: Event) => (lp.search = (e.target as HTMLInputElement).value)}
                        />
                        {!lp.tables && <p data-details-loading>…</p>}
                        <ul data-lookup-tables>
                            {lookupTables().map((t) => (
                                <li onclick={() => pickLookupTable(t)}>
                                    <i class="vp:i-[solar--database-linear]" />
                                    <span>
                                        <b>{t.name}</b>
                                        <small>{t.path}</small>
                                    </span>
                                    {t.likely && <em>{$L.l2747}</em>}
                                </li>
                            ))}
                        </ul>
                    </section>
                ) : (
                    <>
                        <section>
                            <h6>{$L.l2746}</h6>
                            <div data-menu-row>
                                <b>{lp.pick.name}</b>
                                {lp.loaded && (
                                    <small>
                                        {lp.loaded.rows.toLocaleString()} {$L.l2492}
                                        {lp.loaded.capped ? ` · ${$L.l2748}` : ""}
                                    </small>
                                )}
                                <button
                                    type="button"
                                    onclick={() =>
                                        Object.assign(lp, {
                                            pick: undefined,
                                            loaded: undefined,
                                            matches: undefined,
                                            theirKey: undefined,
                                            preview: undefined,
                                            chosen: new Set(),
                                        })
                                    }
                                >
                                    {$L.l2749}
                                </button>
                            </div>
                        </section>
                        {lp.loading && <p data-details-loading>{$L.l2750}</p>}
                        {lp.matches && (
                            <>
                                <section>
                                    <h6>{$L.l2751}</h6>
                                    <div data-menu-row>
                                        <code>{lp.col}</code> =
                                        <select
                                            onchange={(e: Event) =>
                                                chooseLookupKey((e.target as HTMLSelectElement).value)
                                            }
                                        >
                                            {lp.matches.map((x) => (
                                                <option value={x.name} selected={lp.theirKey == x.name}>
                                                    {x.name} · {pct(x.rate)} {$L.l2752}
                                                </option>
                                            ))}
                                        </select>
                                    </div>
                                    {lp.preview && (
                                        <p data-lookup-preview data-ok={lp.preview.matched == lp.preview.total}>
                                            {lp.preview.matched.toLocaleString()} {$L.l2662}{" "}
                                            {lp.preview.total.toLocaleString()} {$L.l2492} {$L.l2753} (
                                            {lp.preview.total ? pct(lp.preview.matched / lp.preview.total) : "0%"})
                                            {lp.unique === false && <em> · {$L.l2754}</em>}
                                        </p>
                                    )}
                                </section>
                                <section>
                                    <h6>{$L.l2755}</h6>
                                    <ul data-lookup-cols>
                                        {lp
                                            .loaded!.columns.filter((c) => c.name != lp.theirKey)
                                            .map((c) => (
                                                <li>
                                                    <label>
                                                        <input
                                                            type="checkbox"
                                                            checked={lp.chosen.has(c.name)}
                                                            onchange={() =>
                                                                lp.chosen.has(c.name)
                                                                    ? lp.chosen.delete(c.name)
                                                                    : lp.chosen.add(c.name)
                                                            }
                                                        />
                                                        <span>{c.name}</span>
                                                        <small>{c.type.toLowerCase()}</small>
                                                    </label>
                                                    {lp.chosen.has(c.name) && !lp.unique && (
                                                        <select
                                                            onchange={(e: Event) =>
                                                                (lp.aggs[c.name] = (e.target as HTMLSelectElement)
                                                                    .value as LookupAgg)
                                                            }
                                                        >
                                                            {(isNum(c.type)
                                                                ? [
                                                                      "sum",
                                                                      "avg",
                                                                      "min",
                                                                      "max",
                                                                      "count",
                                                                      "countDistinct",
                                                                      "value",
                                                                  ]
                                                                : ["count", "countDistinct", "min", "max", "value"]
                                                            ).map((k) => (
                                                                <option value={k} selected={lp.aggs[c.name] == k}>
                                                                    {k == "value" ? $L.l2756 : AGG_LABEL[k as Agg]}
                                                                </option>
                                                            ))}
                                                        </select>
                                                    )}
                                                </li>
                                            ))}
                                    </ul>
                                </section>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-primary vp:btn-sm"
                                    disabled={!lp.chosen.size || !lp.theirKey}
                                    onclick={addLookup}
                                >
                                    {$L.l2256} {lp.chosen.size} {lp.chosen.size == 1 ? $L.l2757 : $L.l2758}
                                </button>
                            </>
                        )}
                        {lp.error && <p data-formula-error>{lp.error}</p>}
                    </>
                )}
            </div>
        );
    };

    const aiPanelView = () => {
        const ap = state.aiPanel!,
            perValue = ap.sample?.length && ap.sampleCost != null ? ap.sampleCost / ap.sample.length : null,
            estimate = perValue != null && ap.values ? perValue * ap.values.length : null;
        const show = (v: unknown) =>
            v === null || v === undefined ? "—" : typeof v == "boolean" ? (v ? $L.l2759 : $L.l2760) : String(v);
        return (
            <div data-grid-side-panel onmousedown={(e: Event) => e.stopPropagation()}>
                <header>
                    <b>
                        <i class="vp:i-[solar--magic-stick-3-linear]" /> {$L.l2745} · {ap.col}
                    </b>
                    <button type="button" onclick={() => ((ap.cancel = true), (state.aiPanel = null))}>
                        ×
                    </button>
                </header>
                <section>
                    <h6>{$L.l2761}</h6>
                    <div data-voice-field>
                        <textarea
                            rows={3}
                            placeholder={$L.l2762}
                            value={ap.prompt}
                            oninput={(e: Event) => (ap.prompt = (e.target as HTMLTextAreaElement).value)}
                        />
                        {m(VoiceMic, {
                            onText: (text) => (ap.prompt = [ap.prompt.trim(), text].filter(Boolean).join(" ")),
                        })}
                    </div>
                    <div data-menu-row>
                        <select
                            onchange={(e: Event) =>
                                (ap.kind = (e.target as HTMLSelectElement).value as AiPanel["kind"])
                            }
                        >
                            {[
                                ["category", $L.l2763],
                                ["text", $L.l2764],
                                ["number", $L.l2765],
                                ["yesno", $L.l2766],
                            ].map(([k, l]) => (
                                <option value={k} selected={ap.kind == k}>
                                    {l}
                                </option>
                            ))}
                        </select>
                        <input
                            placeholder={$L.l2729}
                            value={ap.name}
                            oninput={(e: Event) => (ap.name = (e.target as HTMLInputElement).value)}
                        />
                    </div>
                    {ap.kind == "category" && (
                        <input
                            placeholder={$L.l2767}
                            value={ap.categories}
                            oninput={(e: Event) => (ap.categories = (e.target as HTMLInputElement).value)}
                        />
                    )}
                    <button
                        type="button"
                        class="vp:btn vp:btn-sm"
                        disabled={ap.busy || !ap.prompt.trim() || !!ap.running}
                        onclick={aiSample}
                    >
                        {ap.busy ? $L.l2768 : ap.sample ? $L.l2769 : $L.l2770}
                    </button>
                </section>
                {ap.sample && (
                    <section>
                        <h6>
                            {$L.l2771} {ap.model ? `· ${ap.model}` : ""}
                        </h6>
                        <table data-ai-sample>
                            {ap.sample.map((x) => (
                                <tr>
                                    <td title={x.v}>{x.v}</td>
                                    <td>{show(x.a)}</td>
                                </tr>
                            ))}
                        </table>
                        <p data-ai-cost>
                            {ap.values!.length.toLocaleString()} {$L.l2772}
                            {(ap.distinct ?? 0) > ap.values!.length
                                ? ` (${$L.l2662} ${ap.distinct!.toLocaleString()}; ${$L.l2773})`
                                : ""}
                            {estimate != null ? ` · ${$L.l2774} ${money(estimate)} ${$L.l2775}` : ""}
                        </p>
                        {ap.running ? (
                            <div data-ai-progress>
                                <progress max={ap.running.total} value={ap.running.done} />
                                <small>
                                    {ap.running.done.toLocaleString()} / {ap.running.total.toLocaleString()} ·{" "}
                                    {money(ap.running.cost)}
                                </small>
                                <button type="button" class="vp:btn vp:btn-xs" onclick={() => (ap.cancel = true)}>
                                    {$L.l2776}
                                </button>
                            </div>
                        ) : (
                            <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" onclick={aiRun}>
                                {$L.l2777} ({ap.values!.length.toLocaleString()} {$L.l2660}
                                {estimate != null ? ` · ≈ ${money(estimate)}` : ""})
                            </button>
                        )}
                    </section>
                )}
                {ap.error && <p data-formula-error>{ap.error}</p>}
            </div>
        );
    };

    const groupPanelView = () => (
        <div data-grid-group-panel onmousedown={(e: Event) => e.stopPropagation()}>
            <b>{$L.l2721}</b>
            {[0, 1, 2].map((i) => (
                <select
                    disabled={i > state.group.by.length}
                    onchange={(e: Event) => {
                        const v = (e.target as HTMLSelectElement).value;
                        const by = state.group.by.slice(0, i);
                        if (v) by.push(v, ...state.group.by.slice(i + 1).filter((x) => x != v));
                        state.group.by = by;
                        state.group.collapsed.clear();
                        state.sorts = [];
                        layout();
                        refresh();
                    }}
                >
                    <option value="" selected={!state.group.by[i]}>
                        {i == 0 ? $L.l2722 : $L.l2723}
                    </option>
                    {detailCols()
                        .filter((c) => !isNum(c.type) || /(_id|_code|year|month)$/i.test(c.name))
                        .map((c) => (
                            <option value={c.name} selected={state.group.by[i] == c.name}>
                                {state.labels[c.name] ?? c.name}
                            </option>
                        ))}
                </select>
            ))}
            {grouped().length > 0 && (
                <>
                    <button type="button" onclick={() => (state.group.collapsed.clear(), refresh())}>
                        {$L.l2724}
                    </button>
                    <button
                        type="button"
                        onclick={async () => {
                            const r = await viewRun(
                                `SELECT ${ident("__k0")} AS k FROM ${groupedSql()} AS g WHERE ${ident(DEPTH)} = 1`,
                                5000,
                            );
                            r.forEach((x) =>
                                state.group.collapsed.add(JSON.stringify([(x.k as string | null) ?? null])),
                            );
                            refresh();
                        }}
                    >
                        {$L.l2725}
                    </button>
                </>
            )}
            <button type="button" onclick={() => (state.groupPanel = false)}>
                ×
            </button>
        </div>
    );

    // ------------------------------------------------------------ the steps, saved with the query

    const snapshot = (): GridSteps => ({
        v: 1,
        computed: state.computed.map((c) => ({ name: c.name, text: c.text })),
        lookups: state.lookups.map(({ label, sourceId, path, ourKey, theirKey, cast, cols }) => ({
            label,
            sourceId,
            path,
            ourKey,
            theirKey,
            cast,
            cols,
        })),
        aiCols: state.aiCols.map((c) => ({
            name: c.name,
            from: c.from,
            kind: c.kind,
            prompt: c.prompt,
            answers: [...c.answers],
        })),
        sorts: state.sorts,
        filters: state.filters,
        search: state.search,
        hidden: [...state.hidden],
        widths: state.widths,
        labels: state.labels,
        formats: state.formats,
        casts: state.casts,
        highlights: state.highlights,
        group: { by: grouped(), aggs: state.group.aggs, collapsed: [...state.group.collapsed] },
    });
    let restored = false,
        restoring = false,
        lastSteps = "",
        stepsTimer = 0;
    /** tells Explorer the steps once they settle (not while they are being applied) */
    const emitSteps = () => {
        if (!a.onSteps || restoring || !restored) return;
        const json = JSON.stringify(snapshot());
        if (json == lastSteps) return;
        lastSteps = json;
        clearTimeout(stepsTimer);
        stepsTimer = window.setTimeout(() => a.onSteps?.(JSON.parse(json)), 800);
    };
    /**
     * Applies saved steps to a fresh result: each step is kept only if it still works on these columns (a formula that
     * no longer compiles, a lookup whose table can't be read, a filter on a column that's gone is left out, and said so).
     */
    const restore = async (st: GridSteps) => {
        restoring = true;
        const dropped: Array<string> = [];
        try {
            const has = (c: string) => detailCols().some((x) => x.name == c);
            state.casts = Object.fromEntries(
                Object.entries(st.casts ?? {}).filter(([c]) => a.columns.some((x) => x.name == c)),
            );
            for (const l of st.lookups ?? []) {
                if (!has(l.ourKey) || !a.loadLookup) {
                    dropped.push(l.label);
                    continue;
                }
                try {
                    const loaded = await a.loadLookup(l.sourceId, l.path);
                    state.lookups.push({ ...l, table: loaded.table, path: loaded.path || l.path });
                } catch {
                    dropped.push(l.label);
                }
            }
            for (const c of st.aiCols ?? []) {
                if (!has(c.from)) {
                    dropped.push(c.name);
                    continue;
                }
                const table = `ai_${String(a.table).replace(/\W/g, "_")}_${state.aiCols.length + 1}_${Date.now() % 100000}`;
                const cn = await conn();
                await cn.query(`CREATE OR REPLACE TABLE ${ident(table)} (k VARCHAR, v VARCHAR)`);
                const rows = c.answers.map(
                    ([k, v]) => `(${sqlStr(String(k))}, ${v === null || v === undefined ? "NULL" : sqlStr(String(v))})`,
                );
                for (let i = 0; i < rows.length; i += 500)
                    await cn.query(`INSERT INTO ${ident(table)} VALUES ${rows.slice(i, i + 500).join(", ")}`);
                state.aiCols.push({
                    name: c.name,
                    from: c.from,
                    kind: c.kind,
                    prompt: c.prompt,
                    table,
                    answers: new Map(c.answers),
                });
            }
            state.group = {
                by: (st.group?.by ?? []).filter(has),
                aggs: st.group?.aggs ?? {},
                collapsed: new Set(st.group?.collapsed ?? []),
            };
            for (const c of st.computed ?? []) {
                const err = await keepFormula(c.name, c.text, undefined, undefined, true);
                if (err) dropped.push(`${c.name} (${err})`);
            }
            const ok = (c: string) => detailCols().some((x) => x.name == c) || c == COUNT;
            state.sorts = (st.sorts ?? []).filter((x) => ok(x.col));
            state.filters = Object.fromEntries(Object.entries(st.filters ?? {}).filter(([c]) => ok(c)));
            state.search = st.search ?? "";
            state.hidden = new Set((st.hidden ?? []).filter(ok));
            state.widths = st.widths ?? {};
            state.labels = st.labels ?? {};
            state.formats = st.formats ?? {};
            state.highlights = st.highlights ?? {};
        } finally {
            restoring = false;
            restored = true;
            lastSteps = JSON.stringify(snapshot());
        }
        if (dropped.length) $U.toast.open({ type: "warning", message: `${$L.l2784}: ${dropped.join(", ")}` });
        layout();
        refresh();
    };
    const restoreOnce = () => {
        if (restored || restoring) return;
        if (a.steps === undefined) return; // still being read
        if (!a.steps) {
            // nothing saved: today's state is the baseline (opening a tab saves nothing)
            restored = true;
            lastSteps = JSON.stringify(snapshot());
            return;
        }
        restore(a.steps);
    };

    return {
        oncreate: ({ dom }) => {
            root = dom as HTMLElement;
            canvas = root.querySelector("canvas")!;
            scroller = root.querySelector("[data-grid-scroll]")!;
            spacer = root.querySelector("[data-grid-spacer]")!;
            readTheme();
            layout();
            resize = new ResizeObserver(() => (readTheme(), layout()));
            resize.observe(scroller);
            const repaint = () => (readTheme(), draw());
            themeWatch = new MutationObserver(() => {
                // now, and again once colour transitions have settled
                requestAnimationFrame(repaint);
                clearTimeout(themeTimer);
                themeTimer = window.setTimeout(repaint, 350);
            });
            themeWatch.observe(document.documentElement, {
                attributes: true,
                attributeFilter: ["data-theme", "class", "style"],
            });
            scroller.addEventListener("scroll", draw, { passive: true });
            refresh();
            if (!a.loading) restoreOnce();
        },
        onbeforeupdate: ({ attrs: next }) => {
            if (next.table != a.table || next.run != a.run) {
                // the same query run again (same columns): formulas, filters, grouping and formats stay; other columns: start over
                const same =
                    next.table == a.table &&
                    next.columns.length == a.columns.length &&
                    next.columns.every((c, i) => c.name == a.columns[i]?.name && c.type == a.columns[i]?.type);
                a = next;
                if (!same) reset();
                // the run Apply to query started: its columns keep the formats they had in the grid
                if (carryFormats) ((state.formats = { ...carryFormats }), (carryFormats = null));
                state.count = next.loaded;
                refresh();
            } else if (next.loaded != a.loaded || next.loading != a.loading) {
                // more rows arrived: keep sort, filters and selection, recount and repaint
                a = next;
                refresh();
            } else a = next;
            // saved steps: applied once the rows are in (the steps may arrive after the grid)
            if (!a.loading) restoreOnce();
            return true;
        },
        onremove: () => {
            clearTimeout(searchTimer);
            clearTimeout(stepsTimer);
            resize?.disconnect();
            themeWatch?.disconnect();
            clearTimeout(themeTimer);
            cancelAnimationFrame(raf);
        },
        view: () => {
            emitSteps();
            const filters = Object.entries(state.filters).filter(([, v]) => hasFilter(v));
            return (
                <div data-data-grid style="container-type:inline-size" class="vp:border-base-300 vp:bg-base-100 vp:text-base-content">
                    <span data-grid-probe class="vp:border-base-content/40 vp:bg-base-200 vp:text-primary" />
                    <div data-grid-toolbar>
                        <label>
                            <i class="vp:i-[solar--magnifer-linear]" />
                            <input
                                placeholder={$L.l2490}
                                value={state.search}
                                oninput={(e: InputEvent & { redraw?: boolean }) => {
                                    // typing stays instant; the query runs once typing pauses
                                    e.redraw = false;
                                    state.search = (e.target as HTMLInputElement).value;
                                    clearTimeout(searchTimer);
                                    searchTimer = window.setTimeout(refresh, 250);
                                }}
                            />
                            {m(VoiceMic, {
                                onText: (text) => {
                                    state.search = text;
                                    refresh();
                                },
                            })}
                        </label>
                        {grouped().length > 0 && (
                            <span data-grid-chip data-chip-group>
                                <i class="vp:i-[solar--layers-minimalistic-linear]" />{" "}
                                {grouped()
                                    .map((g) => state.labels[g] ?? g)
                                    .join(" › ")}
                                <button
                                    type="button"
                                    onclick={() => (
                                        (state.group.by = []),
                                        state.group.collapsed.clear(),
                                        layout(),
                                        refresh()
                                    )}
                                >
                                    ×
                                </button>
                            </span>
                        )}
                        {state.sorts.length > 1 && (
                            <span data-grid-chip>
                                ⇅{" "}
                                {state.sorts
                                    .map((s) => `${state.labels[s.col] ?? s.col} ${s.dir == "ASC" ? "▲" : "▼"}`)
                                    .join(", ")}
                                <button type="button" onclick={() => ((state.sorts = []), refresh())}>
                                    ×
                                </button>
                            </span>
                        )}
                        {filters.map(([col, v]) => (
                            <span data-grid-chip>
                                {state.labels[col] ?? col}: {filterLabel(v)}
                                <button type="button" onclick={() => setFilter(col, undefined)}>
                                    ×
                                </button>
                            </span>
                        ))}
                        {state.lookups.map((l, i) => (
                            <span
                                data-grid-chip
                                title={`${l.ourKey} = ${l.label}.${l.theirKey} → ${l.cols.map((c) => c.as).join(", ")}`}
                            >
                                <i class="vp:i-[solar--link-round-angle-linear]" /> {l.label} ({l.cols.length})
                                <button type="button" onclick={() => removeLookup(i)}>
                                    ×
                                </button>
                            </span>
                        ))}
                        {state.aiCols.map((c, i) => (
                            <span data-grid-chip title={`${c.from} → ${c.prompt}`}>
                                <i class="vp:i-[solar--magic-stick-3-linear]" /> {c.name}
                                <button type="button" onclick={() => removeAi(i)}>
                                    ×
                                </button>
                            </span>
                        ))}
                        {state.computed.map((c, i) => (
                            <span data-grid-chip title={`${c.name} = ${c.text}`}>
                                <button
                                    type="button"
                                    data-chip-edit
                                    onclick={() => (state.bar = { index: i, name: c.name, text: c.text })}
                                >
                                    ƒ {c.name}
                                </button>
                                <button
                                    type="button"
                                    onclick={async () => {
                                        const old = state.computed.slice();
                                        state.computed.splice(i, 1);
                                        try {
                                            await sqlRows(`DESCRIBE SELECT * FROM ${detail("local")} AS d LIMIT 1`);
                                        } catch {
                                            state.computed = old;
                                            return $U.toast.open({ type: "error", message: `${$L.l2726} ${c.name}` });
                                        }
                                        delete state.filters[c.name];
                                        state.sorts = state.sorts.filter((s) => s.col != c.name);
                                        layout();
                                        refresh();
                                    }}
                                >
                                    ×
                                </button>
                            </span>
                        ))}
                        {state.hidden.size > 0 && (
                            <button
                                type="button"
                                data-grid-chip
                                onclick={() => (state.hidden.clear(), layout(), refresh())}
                            >
                                {state.hidden.size} {$L.l2491}
                            </button>
                        )}
                        <span class="vp:grow" />
                        {a.remote && (a.capped || state.remote) && (
                            <button
                                type="button"
                                data-grid-remote
                                data-active={state.remote}
                                title={state.remote ? $L.l2785 : $L.l2786}
                                onclick={() => {
                                    state.remote = !state.remote;
                                    state.sel = null;
                                    refresh();
                                }}
                            >
                                <i class="vp:i-[solar--server-square-cloud-linear]" />
                                {state.remote ? $L.l2787 : $L.l2788}
                            </button>
                        )}
                        <small data-grid-status>
                            {state.remote && state.counting ? `${$L.l2789}… ` : ""}
                            {state.count.toLocaleString()}
                            {!grouped().length && !state.remote && state.count != a.loaded
                                ? ` / ${a.loaded.toLocaleString()}`
                                : ""}{" "}
                            {grouped().length ? $L.l2727 : $L.l2492}
                            {a.elapsedMs ? ` · ${(a.elapsedMs / 1000).toFixed(1)}s` : ""}
                            {a.engine && (
                                <span data-grid-engine title={a.engineSql ? `${$L.l3942}\n${a.engineSql}` : undefined}>
                                    <i class="vp:i-[hugeicons--cpu]" />
                                    {a.engine.replace(/ \((trino|spark|duckdb)\)$/, "")}
                                </span>
                            )}
                            {a.engine && !!a.catalogs?.length && (
                                <span
                                    data-grid-catalogs
                                    data-cross={a.engineDialect == "engine" ? "" : undefined}
                                    title={`${$L.l5965}: ${a.catalogs.map((c) => `${c.name} (${c.platform})`).join(", ")}${a.engineDialect == "engine" ? `\n${$L.l5966}` : ""}`}
                                >
                                    {a.catalogs.map((c) => (
                                        <span data-grid-catalog>
                                            {catalogIcon(c.platform) && <img src={catalogIcon(c.platform)} alt="" />}
                                            {c.name}
                                        </span>
                                    ))}
                                </span>
                            )}
                            {state.countMs ? ` · ${$L.l2493} ${state.countMs} ms` : ""}
                            {state.remote
                                ? ` · ${$L.l2790}`
                                : a.loading
                                  ? ` · ${$L.l2503}`
                                  : a.capped
                                    ? ` · ${$L.l2494} ${(a.maxRows ?? a.loaded).toLocaleString()}`
                                    : ""}
                        </small>
                        <button
                            type="button"
                            class="vp:btn vp:btn-ghost vp:btn-xs"
                            data-grid-profile
                            data-active={state.profileOn}
                            title={$L.l3173}
                            onclick={() => {
                                state.profileOn = !state.profileOn;
                                try {
                                    localStorage.setItem(PROFILE_KEY, state.profileOn ? "on" : "off");
                                } catch {
                                    /* still toggles */
                                }
                                state.profileKey = "";
                                layout();
                                draw();
                                void computeProfiles();
                            }}
                        >
                            <i class="vp:i-[solar--chart-square-linear]" /> <span data-grid-label>{$L.l2501}</span>
                        </button>
                        <button
                            type="button"
                            class="vp:btn vp:btn-ghost vp:btn-xs"
                            data-grid-group
                            title={$L.l2728}
                            data-active={grouped().length > 0}
                            onclick={() => (state.groupPanel = !state.groupPanel)}
                        >
                            <i class="vp:i-[solar--layers-minimalistic-linear]" /> <span data-grid-label>{$L.l2728}</span>
                        </button>
                        <button
                            type="button"
                            class="vp:btn vp:btn-ghost vp:btn-xs"
                            title={$L.l2504}
                            data-grid-add-column
                            onclick={() => (state.bar = { name: `Column ${state.computed.length + 1}`, text: "" })}
                        >
                            <i class="vp:i-[solar--calculator-minimalistic-linear]" /> <span data-grid-label>{$L.l2506}</span>
                        </button>
                        {a.onToSql && !!stepsSummary() && !state.remote && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                data-grid-to-sql
                                disabled={a.loading || state.remote || !stepsSummary()}
                                title={$L.l3126}
                                onclick={async () => {
                                    // number formats (24.9 %) follow their columns into the new query, under the
                                    // names it gives them; the rest of the steps are in the SQL now
                                    const g = grouped(),
                                        formats = Object.fromEntries(
                                            Object.entries(state.formats).map(([k, f]) => [
                                                g.length ? labelOf(k) : (state.labels[k] ?? k),
                                                f,
                                            ]),
                                        );
                                    if (await a.onToSql!(transformSql(true), stepsSummary())) {
                                        reset();
                                        state.formats = { ...formats };
                                        carryFormats = formats;
                                        m.redraw();
                                    }
                                }}
                            >
                                <i class="vp:i-[solar--code-square-linear]" /> <span data-grid-label>{$L.l3127}</span>
                            </button>
                        )}
                        {a.onSave && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                data-grid-save
                                title={$L.l2509}
                                disabled={a.loading}
                                onclick={() => a.onSave!(transformSql(), stepsSummary())}
                            >
                                <i class="vp:i-[solar--database-linear]" /> <span data-grid-label>{$L.l2509}</span>
                            </button>
                        )}
                        {a.onSaveWorkbook && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                data-grid-workbook
                                title={$L.l2523}
                                disabled={a.loading}
                                onclick={() => a.onSaveWorkbook!(exportArrow, stepsSummary())}
                            >
                                <i class="vp:i-[solar--document-add-linear]" /> <span data-grid-label>{$L.l2523}</span>
                            </button>
                        )}
                        {a.onLinkSheet && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                data-grid-linked
                                title={$L.linkedOpen}
                                disabled={a.loading}
                                onclick={() => a.onLinkSheet!()}
                            >
                                <i class="vp:i-[solar--link-round-linear]" /> <span data-grid-label>{$L.linkedOpen}</span>
                            </button>
                        )}
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" title="CSV" onclick={exportCsv}>
                            <i class="vp:i-[solar--download-minimalistic-linear]" /> <span data-grid-label>CSV</span>
                        </button>
                    </div>
                    {state.groupPanel && groupPanelView()}
                    {/* keyed (a new bar per column edited) in a fragment of its own: Mithril doesn't mix keyed and unkeyed siblings */}
                    {state.bar && [
                        m(FormulaBar, {
                            key: `${state.bar.index ?? "new"}-${state.bar.name}`,
                            name: state.bar.name,
                            text: state.bar.text,
                            editing: state.bar.index !== undefined,
                            columns: namesBefore(state.bar.index ?? state.computed.length).filter(
                                (n) => n != state.bar?.name || state.bar.index === undefined,
                            ),
                            preview: (name, text) => previewFormula(name, text, state.bar?.index),
                            save: (name, text, format) => keepFormula(name, text, state.bar?.index, format),
                            ai: a.aiFormula
                                ? async (prompt, previous) => {
                                      const at = state.bar?.index ?? state.computed.length;
                                      const rows = await sqlRows(`SELECT * FROM ${detail("local", at)} AS d LIMIT 3`);
                                      const columns = namesBefore(at).map((n) => {
                                          const t = detailCols().find((c) => c.name == n)?.type ?? "";
                                          return {
                                              name: n,
                                              type: t.toLowerCase(),
                                              samples: rows.map((r) => fmt(r[n], t)).filter((v) => v != "null"),
                                          };
                                      });
                                      return a.aiFormula!(
                                          prompt,
                                          columns,
                                          FUNCTIONS.map((f) => `${f.sig} — ${f.desc}`).join("\n"),
                                          previous,
                                      );
                                  }
                                : undefined,
                            cancel: () => (state.bar = null),
                        }),
                    ]}
                    <div data-grid-body>
                        <canvas />
                        <div
                            data-grid-scroll
                            // the canvas draws the headers: their layout (row-number gutter, then each column's name and
                            // width) for automation and assistive tools that need a column's position
                            data-grid-cols={JSON.stringify([numWidth(), visibleCols().map((c) => [c.name, widthOf(c)])])}
                            tabindex={0}
                            onkeydown={onKey}
                            onmousedown={(ev: MouseEvent) => {
                                const h = hit(ev);
                                if (h.row == -1 && h.col >= 0) {
                                    const c = visibleCols()[h.col]!;
                                    if (h.edge)
                                        dragging = { kind: "resize", col: c.name, x0: ev.clientX, w0: widthOf(c) };
                                    else if (h.px > h.colX + widthOf(c) - 22) openMenu(c.name, ev);
                                    else {
                                        // click: sort by this column (asc → desc → off); shift+click: add it as a further sort
                                        const cur = state.sorts.find((s) => s.col == c.name);
                                        const nextDir = !cur ? "ASC" : cur.dir == "ASC" ? "DESC" : null;
                                        if (ev.shiftKey)
                                            state.sorts = nextDir
                                                ? cur
                                                    ? state.sorts.map((s) =>
                                                          s.col == c.name ? { ...s, dir: nextDir } : s,
                                                      )
                                                    : [...state.sorts, { col: c.name, dir: nextDir }]
                                                : state.sorts.filter((s) => s.col != c.name);
                                        else state.sorts = nextDir ? [{ col: c.name, dir: nextDir }] : [];
                                        refresh();
                                    }
                                    return;
                                }
                                if (h.row >= 0 && h.row < state.count && h.col >= 0) {
                                    // a group's row: its key cell opens / closes the group
                                    const g = grouped(),
                                        row = rowAt(h.row),
                                        c = visibleCols()[h.col]!;
                                    if (g.length && row && g.includes(c.name)) {
                                        const depth = Number(row[DEPTH]);
                                        if (depth > 0 && depth < g.length && g.indexOf(c.name) == depth - 1) {
                                            const key = keyOf(row, depth);
                                            state.group.collapsed.has(key)
                                                ? state.group.collapsed.delete(key)
                                                : state.group.collapsed.add(key);
                                            refresh();
                                            return;
                                        }
                                    }
                                    state.sel =
                                        ev.shiftKey && state.sel
                                            ? { ...state.sel, r2: h.row, c2: h.col }
                                            : { r1: h.row, c1: h.col, r2: h.row, c2: h.col };
                                    dragging = { kind: "select" };
                                    state.menu = null;
                                    draw();
                                }
                            }}
                            onmousemove={(ev: MouseEvent & { redraw?: boolean }) => {
                                ev.redraw = false;
                                const h = hit(ev);
                                scroller.style.cursor =
                                    h.row == -1 && h.edge ? "col-resize" : h.row == -1 ? "pointer" : "cell";
                                if (dragging?.kind == "resize") {
                                    state.widths[dragging.col] = Math.max(48, dragging.w0 + ev.clientX - dragging.x0);
                                    layout();
                                } else if (dragging?.kind == "select" && state.sel && h.row >= 0 && h.col >= 0) {
                                    state.sel = { ...state.sel, r2: Math.min(h.row, state.count - 1), c2: h.col };
                                    draw();
                                }
                            }}
                            onmouseup={(ev: MouseEvent & { redraw?: boolean }) => (
                                (ev.redraw = false),
                                (dragging = null)
                            )}
                            ondblclick={(ev: MouseEvent) => {
                                const h = hit(ev);
                                if (h.row == -1 && h.edge && h.col >= 0) autofit(visibleCols()[h.col]!.name);
                            }}
                        >
                            <div data-grid-spacer />
                        </div>
                        {state.menu && menuView()}
                        {state.details && detailsView()}
                        {state.lookupPanel && lookupPanelView()}
                        {state.aiPanel && aiPanelView()}
                    </div>
                </div>
            );
        },
    };
};

interface DetailData {
    type: string;
    stats: Record<string, unknown>;
    dist: Array<{ label: string; n: number }>;
    meta?: ColumnMeta;
    checks: Array<{ label: string; bad: number; expr: string; detail?: string }>;
}

interface LookupPanel {
    col: string;
    tables?: Array<{ id: string; name: string; path?: string }>;
    search: string;
    pick?: { id: string; name: string; path?: string };
    loading?: boolean;
    loaded?: {
        table: string;
        columns: Array<{ name: string; type: string }>;
        path: string;
        rows: number;
        capped: boolean;
    };
    matches?: Array<{ name: string; type: string; rate: number }>;
    theirKey?: string;
    unique?: boolean;
    chosen: Set<string>;
    aggs: Record<string, LookupAgg>;
    preview?: { matched: number; total: number };
    error?: string;
}

interface AiPanel {
    col: string;
    name: string;
    prompt: string;
    kind: "text" | "category" | "number" | "yesno";
    categories: string;
    values?: Array<string>;
    distinct?: number;
    sample?: Array<{ v: string; a: unknown }>;
    sampleCost?: number | null;
    model?: string;
    busy?: boolean;
    running?: { done: number; total: number; cost: number };
    cancel?: boolean;
    error?: string;
}
