import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { conn, ident, rows as sqlRows, type Row } from "@elements/DataGrid/duck";
import { parseFormula, type Formula } from "@elements/DataGrid/formula";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";

/**
 * Canvas data grid over a DuckDB-WASM table (Sigma-style): only the visible cells are painted, rows are read from
 * DuckDB in blocks as you scroll, and sort / filter / search / profile run as DuckDB SQL in the browser, so a million
 * rows scroll and sort like a hundred. Header and row numbers are frozen; columns resize; cells select and copy.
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
    /** a new value per query run: sort, filters and calculated columns reset */
    run?: number;
    /**
     * Save to source (Sigma-style write-back): receives the grid's steps — calculated columns, filters, search, visible
     * columns — as one DuckDB SELECT over the table __vp_source__ (the query that produced the rows).
     */
    onSave?: (transform: string, summary: string) => void;
    /**
     * Save to WorkIQ: receives a function returning the rows as shown (visible and calculated columns, filters, search,
     * sort; at most a sheet's 1,048,575 rows) as an Arrow IPC stream, to become an Excel workbook.
     */
    onSaveWorkbook?: (rows: () => Promise<Uint8Array>, summary: string) => void;
}

const ROW = 26,
    HEAD = 30,
    BLOCK = 500,
    PAD = 8,
    MAX_SCROLL = 30_000_000; // browsers cap element height (~33.5M px): taller results scroll proportionally

const isNum = (t: string) =>
    /^(TINYINT|SMALLINT|INTEGER|BIGINT|HUGEINT|UTINYINT|USMALLINT|UINTEGER|UBIGINT|FLOAT|DOUBLE|REAL|DECIMAL)/i.test(t);
const isDate = (t: string) => /^(DATE|TIMESTAMP)/i.test(t);
const sqlStr = (s: string) => `'${s.replace(/'/g, "''")}'`;
const nf = new Intl.NumberFormat(undefined, { maximumFractionDigits: 4 });

const fmt = (v: unknown, type: string): string => {
    if (v === null || v === undefined) return "null";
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
    if (typeof v == "object") return JSON.stringify(v);
    return String(v);
};

/** A filter typed in a column menu: numbers accept >, <, >=, <=, =, a..b; anything else is "contains". */
const filterSql = (col: string, type: string, text: string, portable = false) => {
    const c = ident(col),
        t = text.trim();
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
        return `LOWER(${/VARCHAR|TEXT|STRING|CHAR/i.test(type) ? c : `CAST(${c} AS VARCHAR(4000))`}) LIKE ${sqlStr(`%${t.toLowerCase()}%`)}`;
    return `CAST(${c} AS VARCHAR) ILIKE ${sqlStr(`%${t}%`)}`;
};

export const DataGrid: m.ClosureComponent<DataGrid> = ({ attrs }) => {
    let a = attrs;
    const state = {
        sort: null as null | { col: string; dir: "ASC" | "DESC" },
        filters: {} as Record<string, string>,
        search: "",
        hidden: new Set<string>(),
        computed: [] as Array<Formula & { type: string }>,
        widths: {} as Record<string, number>,
        count: a.loaded,
        countMs: 0,
        version: 0,
        sel: null as null | { r1: number; c1: number; r2: number; c2: number },
        menu: null as null | { col: string; x: number; y: number; filter: string; profile?: Array<[string, string]> },
    };
    const blocks = new Map<number, Array<Row> | "loading">();
    let root: HTMLElement, canvas: HTMLCanvasElement, scroller: HTMLElement, spacer: HTMLElement;
    let searchTimer = 0;
    let raf = 0,
        resize: ResizeObserver | undefined,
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

    /** the result's columns plus calculated ones */
    const cols = () => [...a.columns, ...state.computed.map((c) => ({ name: c.name, type: c.type }))];
    /** what the grid reads: the DuckDB table, with calculated columns when there are some */
    const src = () =>
        state.computed.length
            ? `(SELECT *, ${state.computed.map((c) => `${c.sql} AS ${ident(c.name)}`).join(", ")} FROM ${ident(a.table)})`
            : ident(a.table);
    const visibleCols = () => cols().filter((c) => !state.hidden.has(c.name));
    const numWidth = () => Math.max(48, 14 + String(state.count).length * 8);
    const widthOf = (c: { name: string; type: string }) =>
        state.widths[c.name] ?? (isNum(c.type) ? 120 : isDate(c.type) ? 150 : 170);
    const totalWidth = () => numWidth() + visibleCols().reduce((s, c) => s + widthOf(c), 0);
    const contentHeight = () => HEAD + state.count * ROW;
    const scale = () => Math.max(1, contentHeight() / MAX_SCROLL);

    const where = (portable = false) => {
        const parts = Object.entries(state.filters)
            .map(([col, t]) => filterSql(col, cols().find((c) => c.name == col)?.type ?? "", t, portable))
            .filter(Boolean);
        const q = state.search.trim();
        if (q) {
            // text columns only: casting every number and date of a million rows to text is what makes search slow
            const text = cols()
                .filter((c) => /VARCHAR|TEXT|STRING|CHAR/i.test(c.type))
                .map((c) =>
                    portable
                        ? `LOWER(${ident(c.name)}) LIKE ${sqlStr(`%${q.toLowerCase()}%`)}`
                        : `${ident(c.name)} ILIKE ${sqlStr(`%${q}%`)}`,
                );
            if (text.length) parts.push(`(${text.join(" OR ")})`);
        }
        return parts.length ? ` WHERE ${parts.join(" AND ")}` : "";
    };
    const order = () => (state.sort ? ` ORDER BY ${ident(state.sort.col)} ${state.sort.dir} NULLS LAST` : "");

    /** Re-reads the count and drops cached blocks after a sort / filter / search change. */
    const refresh = async () => {
        const v = ++state.version;
        blocks.clear();
        const t0 = performance.now();
        const r = await sqlRows(`SELECT count(*)::BIGINT AS n FROM ${src()}${where()}`);
        if (v != state.version) return;
        state.count = Number(r[0]?.n ?? 0);
        state.countMs = Math.round(performance.now() - t0);
        layout();
        m.redraw();
    };

    const block = (b: number) => {
        const got = blocks.get(b);
        if (got) return got == "loading" ? null : got;
        blocks.set(b, "loading");
        const v = state.version;
        sqlRows(`SELECT * FROM ${src()}${where()}${order()} LIMIT ${BLOCK} OFFSET ${b * BLOCK}`)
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

    const layout = () => {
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

    const paint = () => {
        if (!canvas) return;
        const ctx = canvas.getContext("2d")!;
        const dpr = window.devicePixelRatio || 1;
        const W = canvas.width / dpr,
            H = canvas.height / dpr;
        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
        ctx.fillStyle = theme.bg;
        ctx.fillRect(0, 0, W, H);
        ctx.font = "12px ui-sans-serif, system-ui, -apple-system, sans-serif";
        ctx.textBaseline = "middle";
        const cols = visibleCols(),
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
            if (r % 2 == 1) {
                ctx.fillStyle = theme.head;
                ctx.globalAlpha = 0.45;
                ctx.fillRect(nw, y, W, ROW);
                ctx.globalAlpha = 1;
            }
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
                const text = fmt(v, c.type);
                ctx.fillStyle = v === null || v === undefined ? theme.muted : theme.text;
                const t = clipText(text, w - PAD * 2);
                if (isNum(c.type) && v !== null) {
                    ctx.textAlign = "right";
                    ctx.fillText(t, x + w - PAD, y + ROW / 2);
                } else {
                    ctx.textAlign = "left";
                    ctx.fillText(t, x + PAD, y + ROW / 2);
                }
            }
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
        ctx.font = "600 12px ui-sans-serif, system-ui, -apple-system, sans-serif";
        for (const { c, x, w } of xs) {
            const filtered = !!state.filters[c.name];
            const sorted = state.sort?.col == c.name ? (state.sort.dir == "ASC" ? " ▲" : " ▼") : "";
            ctx.fillStyle = filtered || sorted ? theme.accent : theme.text;
            ctx.textAlign = "left";
            ctx.fillText(clipText(c.name + sorted + (filtered ? " ⏷" : ""), w - PAD * 2 - 14), x + PAD, HEAD / 2);
            ctx.fillStyle = theme.muted;
            ctx.textAlign = "right";
            ctx.fillText("▾", x + w - 6, HEAD / 2);
            ctx.strokeStyle = theme.line;
            ctx.beginPath();
            ctx.moveTo(x + w - 0.5, 0);
            ctx.lineTo(x + w - 0.5, HEAD);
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
        const c = cols().find((x) => x.name == col)!;
        const sample = await sqlRows(`SELECT ${ident(col)} AS v FROM ${src()}${where()}${order()} LIMIT 300`);
        const w = Math.max(
            ctx.measureText(col).width + 40,
            ...sample.map((r) => ctx.measureText(fmt(r.v, c.type)).width + PAD * 2 + 4),
        );
        state.widths[col] = Math.min(480, Math.ceil(w));
        layout();
    };

    const openMenu = (col: string, ev: MouseEvent) => {
        const rect = root.getBoundingClientRect();
        state.menu = {
            col,
            x: Math.min(ev.clientX - rect.left, rect.width - 280),
            y: HEAD + 4,
            filter: state.filters[col] ?? "",
        };
        m.redraw();
    };

    const profile = async (col: string) => {
        const c = ident(col),
            t = src();
        const type = cols().find((x) => x.name == col)?.type ?? "";
        const [s] = await sqlRows(
            `SELECT count(*)::BIGINT AS rows, count(${c})::BIGINT AS filled, approx_count_distinct(${c})::BIGINT AS distinct_values` +
                (isNum(type) || isDate(type) ? `, min(${c})::VARCHAR AS min, max(${c})::VARCHAR AS max` : "") +
                (isNum(type) ? `, round(avg(${c}), 4)::VARCHAR AS mean` : "") +
                ` FROM ${t}${where()}`,
        );
        const top = await sqlRows(
            `SELECT ${c}::VARCHAR AS v, count(*)::BIGINT AS n FROM ${t}${where()} GROUP BY 1 ORDER BY 2 DESC LIMIT 5`,
        );
        if (!state.menu || state.menu.col != col) return;
        state.menu.profile = [
            ...Object.entries(s ?? {}).map(([k, v]) => [k.replace("_", " "), fmt(v, "VARCHAR")] as [string, string]),
            ...top.map((r) => [`top · ${r.v ?? "null"}`, Number(r.n).toLocaleString()] as [string, string]),
        ];
        m.redraw();
    };

    const copySelection = async () => {
        const s = state.sel;
        if (!s) return;
        const cols = visibleCols().slice(Math.min(s.c1, s.c2), Math.max(s.c1, s.c2) + 1);
        const r1 = Math.min(s.r1, s.r2),
            n = Math.min(Math.abs(s.r2 - s.r1) + 1, 100_000);
        const data = await sqlRows(
            `SELECT ${cols.map((c) => ident(c.name)).join(", ")} FROM ${src()}${where()}${order()} LIMIT ${n} OFFSET ${r1}`,
        );
        const tsv = [
            cols.map((c) => c.name).join("\t"),
            ...data.map((r) => cols.map((c) => fmt(r[c.name], c.type).replace(/[\t\n]/g, " ")).join("\t")),
        ].join("\n");
        await navigator.clipboard.writeText(tsv).catch(() => undefined);
        $U.toast.open({ type: "success", message: `${$L.l2495} ${data.length.toLocaleString()} × ${cols.length}` });
    };

    /** Adds a calculated column from a spreadsheet-style formula, checked by DuckDB before it is kept. */
    const addColumn = async (initial = "") => {
        const text = await WorkIqDialog.ask({
            title: $L.l2504,
            message: $L.l2505,
            value: initial,
            placeholder: "Margin = [Revenue] - [Cost]",
            ok: $L.l2506,
        });
        if (!text) return;
        try {
            const f = parseFormula(
                text,
                cols().map((c) => c.name),
                `Column ${state.computed.length + 1}`,
            );
            const [d] = await sqlRows(`DESCRIBE SELECT ${f.sql} AS ${ident(f.name)} FROM ${src()} LIMIT 1`);
            state.computed.push({ ...f, type: String(d?.column_type ?? "VARCHAR") });
            layout();
            refresh();
        } catch (e) {
            $U.toast.open({ type: "error", message: String((e as Error).message ?? e).replace(/^.*?Error: /, "") });
            addColumn(text);
        }
    };

    /** The grid's steps as one SELECT over __vp_source__ (sort is left out: views and tables have no order). */
    const transformSql = () => {
        const calc = state.computed.map((c) => `, ${c.sql} AS ${ident(c.name)}`).join("");
        return `SELECT ${visibleCols()
            .map((c) => ident(c.name))
            .join(", ")} FROM (SELECT s.*${calc} FROM __vp_source__ AS s) AS t${where(true)}`;
    };
    const stepsSummary = () =>
        [
            state.computed.length ? `${state.computed.length} ${$L.l2507}` : "",
            Object.values(state.filters).filter(Boolean).length
                ? `${Object.values(state.filters).filter(Boolean).length} ${$L.l2508}`
                : "",
            state.search.trim() ? `${$L.l2490.toLowerCase()} "${state.search.trim()}"` : "",
            state.hidden.size ? `${state.hidden.size} ${$L.l2491}` : "",
        ]
            .filter(Boolean)
            .join(" · ");

    /** The rows as shown, as an Arrow IPC stream (for a WorkIQ workbook). */
    const exportArrow = async () => {
        const c = await conn();
        const t = await c.query(
            `SELECT ${visibleCols()
                .map((x) => ident(x.name))
                .join(", ")} FROM ${src()}${where()}${order()} LIMIT 1048575`,
        );
        const { tableToIPC } = await import("apache-arrow");
        return tableToIPC(t as any, "stream");
    };

    const exportCsv = async () => {
        const c = await conn();
        const db = await (await import("@elements/DataGrid/duck")).duck();
        const file = `${a.table}.csv`;
        await c.query(`COPY (SELECT * FROM ${src()}${where()}${order()}) TO '${file}' (HEADER, DELIMITER ',')`);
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
            scroller.addEventListener("scroll", draw, { passive: true });
            refresh();
        },
        onbeforeupdate: ({ attrs: next }) => {
            if (next.table != a.table || next.run != a.run) {
                a = next;
                state.computed = [];
                state.hidden.clear();
                state.sort = null;
                state.filters = {};
                state.search = "";
                state.sel = null;
                state.count = next.loaded;
                refresh();
            } else if (next.loaded != a.loaded || next.loading != a.loading) {
                // more rows arrived: keep sort, filters and selection, recount and repaint
                a = next;
                refresh();
            } else a = next;
            return true;
        },
        onremove: () => {
            clearTimeout(searchTimer);
            resize?.disconnect();
            cancelAnimationFrame(raf);
        },
        view: () => {
            const filters = Object.entries(state.filters).filter(([, v]) => v);
            return (
                <div data-data-grid class="vp:border-base-300 vp:bg-base-100 vp:text-base-content">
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
                        </label>
                        {filters.map(([col, v]) => (
                            <span data-grid-chip>
                                {col}: {v}
                                <button type="button" onclick={() => (delete state.filters[col], refresh())}>
                                    ×
                                </button>
                            </span>
                        ))}
                        {state.computed.map((c, i) => (
                            <span data-grid-chip title={c.sql}>
                                <i class="vp:i-[solar--calculator-minimalistic-linear]" /> {c.name}
                                <button
                                    type="button"
                                    onclick={() => (
                                        state.computed.splice(i, 1),
                                        delete state.filters[c.name],
                                        layout(),
                                        refresh()
                                    )}
                                >
                                    ×
                                </button>
                            </span>
                        ))}
                        {state.hidden.size > 0 && (
                            <button type="button" data-grid-chip onclick={() => (state.hidden.clear(), layout())}>
                                {state.hidden.size} {$L.l2491}
                            </button>
                        )}
                        <span class="vp:grow" />
                        <small data-grid-status>
                            {state.count.toLocaleString()}
                            {state.count != a.loaded ? ` / ${a.loaded.toLocaleString()}` : ""} {$L.l2492}
                            {a.elapsedMs ? ` · ${(a.elapsedMs / 1000).toFixed(1)}s` : ""}
                            {state.countMs ? ` · ${$L.l2493} ${state.countMs} ms` : ""}
                            {a.loading
                                ? ` · ${$L.l2503}`
                                : a.capped
                                  ? ` · ${$L.l2494} ${(a.maxRows ?? a.loaded).toLocaleString()}`
                                  : ""}
                        </small>
                        <button
                            type="button"
                            class="vp:btn vp:btn-ghost vp:btn-xs"
                            title={$L.l2504}
                            data-grid-add-column
                            onclick={() => addColumn()}
                        >
                            <i class="vp:i-[solar--calculator-minimalistic-linear]" /> {$L.l2506}
                        </button>
                        {a.onSave && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                data-grid-save
                                disabled={a.loading}
                                onclick={() => a.onSave!(transformSql(), stepsSummary())}
                            >
                                <i class="vp:i-[solar--database-linear]" /> {$L.l2509}
                            </button>
                        )}
                        {a.onSaveWorkbook && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                data-grid-workbook
                                disabled={a.loading}
                                onclick={() => a.onSaveWorkbook!(exportArrow, stepsSummary())}
                            >
                                <i class="vp:i-[solar--document-add-linear]" /> {$L.l2523}
                            </button>
                        )}
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" title="CSV" onclick={exportCsv}>
                            <i class="vp:i-[solar--download-minimalistic-linear]" /> CSV
                        </button>
                    </div>
                    <div data-grid-body>
                        <canvas />
                        <div
                            data-grid-scroll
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
                                        state.sort =
                                            state.sort?.col != c.name
                                                ? { col: c.name, dir: "ASC" }
                                                : state.sort.dir == "ASC"
                                                  ? { col: c.name, dir: "DESC" }
                                                  : null;
                                        refresh();
                                    }
                                    return;
                                }
                                if (h.row >= 0 && h.row < state.count && h.col >= 0) {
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
                        {state.menu && (
                            <div
                                data-grid-menu
                                style={{ left: `${state.menu.x}px`, top: `${state.menu.y + 40}px` }}
                                onmousedown={(e: Event) => e.stopPropagation()}
                            >
                                <b>{state.menu.col}</b>
                                <div class="vp:flex vp:gap-1">
                                    <button
                                        type="button"
                                        onclick={() => (
                                            (state.sort = { col: state.menu!.col, dir: "ASC" }),
                                            (state.menu = null),
                                            refresh()
                                        )}
                                    >
                                        ▲ {$L.l2496}
                                    </button>
                                    <button
                                        type="button"
                                        onclick={() => (
                                            (state.sort = { col: state.menu!.col, dir: "DESC" }),
                                            (state.menu = null),
                                            refresh()
                                        )}
                                    >
                                        ▼ {$L.l2497}
                                    </button>
                                </div>
                                <input
                                    placeholder={
                                        isNum(cols().find((c) => c.name == state.menu!.col)?.type ?? "")
                                            ? $L.l2498
                                            : $L.l2499
                                    }
                                    value={state.menu.filter}
                                    oncreate={({ dom }) => (dom as HTMLInputElement).focus()}
                                    oninput={(e: Event) => (state.menu!.filter = (e.target as HTMLInputElement).value)}
                                    onkeydown={(e: KeyboardEvent) => {
                                        if (e.key == "Enter") {
                                            state.filters[state.menu!.col] = state.menu!.filter;
                                            state.menu = null;
                                            refresh();
                                        }
                                        if (e.key == "Escape") state.menu = null;
                                    }}
                                />
                                <div class="vp:flex vp:gap-1">
                                    <button
                                        type="button"
                                        onclick={() => (
                                            (state.filters[state.menu!.col] = state.menu!.filter),
                                            (state.menu = null),
                                            refresh()
                                        )}
                                    >
                                        {$L.l2500}
                                    </button>
                                    <button type="button" onclick={() => profile(state.menu!.col)}>
                                        {$L.l2501}
                                    </button>
                                    <button
                                        type="button"
                                        onclick={() => (
                                            state.hidden.add(state.menu!.col),
                                            (state.menu = null),
                                            layout()
                                        )}
                                    >
                                        {$L.l2502}
                                    </button>
                                    <button type="button" onclick={() => (state.menu = null)}>
                                        ×
                                    </button>
                                </div>
                                {state.menu.profile && (
                                    <dl>
                                        {state.menu.profile.map(([k, v]) => (
                                            <>
                                                <dt>{k}</dt>
                                                <dd>{v}</dd>
                                            </>
                                        ))}
                                    </dl>
                                )}
                            </div>
                        )}
                    </div>
                </div>
            );
        },
    };
};
