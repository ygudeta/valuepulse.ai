import m from "mithril";
import { Node } from "@tiptap/core";
import type { Editor } from "@tiptap/core";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { ChartBoard } from "@elements/ChartBoard";
import { KpiError, KpiSkeleton } from "@elements/KpiStates";

/*
 * Live data blocks on wiki pages. The page holds only a reference (table, optional data product, display type, title).
 * Each viewer's browser asks POST /wiki/data-block, which runs the query with that viewer's own access: a refusal comes
 * back as a status with no rows, so there is nothing to show (and nothing cached) for someone without a grant.
 */

export type BlockDisplay = "kpi" | "chart" | "table";
export type BlockRef = { table: string; product?: number | string | null; display: BlockDisplay; title: string };

type Result = {
    status: "ok" | "no-access" | "deleted" | "error";
    message?: string;
    title?: string;
    certification?: string;
    asOf?: string;
    columns?: Array<{ name: string; type?: string }>;
    rows?: Array<Array<unknown>>;
    truncated?: boolean;
    rowCap?: number;
    explorer?: string;
};

const DISPLAYS: Array<[BlockDisplay, string, string]> = [
    ["kpi", "KPI tile", "vp:i-[solar--chart-square-linear]"],
    ["chart", "Chart", "vp:i-[solar--chart-2-linear]"],
    ["table", "Compact table", "vp:i-[solar--table-linear]"],
];
const CHART_POINTS = 20;
const MAX_COLUMNS = 6;

const load = (b: BlockRef) =>
    $U.http.query<Result>({
        method: "POST",
        url: "/wiki/data-block",
        body: { table: b.table, product: b.product ? Number(b.product) : null, display: b.display },
        background: true,
    });

const label = (name: string) => name.replace(/_/g, " ").replace(/\b\w/g, (c) => c.toUpperCase());
const asNumber = (v: unknown) => (v === null || v === undefined || String(v).trim() === "" ? NaN : Number(v));
const isNumeric = (rows: Array<Array<unknown>>, i: number) => rows.length > 0 && rows.some((r) => Number.isFinite(asNumber(r[i]))) && rows.every((r) => r[i] == null || Number.isFinite(asNumber(r[i])));
const certLabel = (c?: string) => (!c || c == "none" ? "Not certified" : c.charAt(0).toUpperCase() + c.slice(1).toLowerCase());

/** The columns a KPI / chart reads: the first number column, and for a chart the first other column as its label. */
const shape = (r: Result) => {
    const cols = r.columns ?? [],
        rows = r.rows ?? [];
    // the number column and the label column that vary the most (the first one when they tie): a flag or an id says little
    const distinct = (i: number) => new Set(rows.map((r) => String(r[i] ?? ""))).size;
    const best = (ok: (i: number) => boolean) =>
        cols.reduce((at, _, i) => (ok(i) && (at < 0 || distinct(i) > distinct(at)) ? i : at), -1);
    const value = best((i) => isNumeric(rows, i));
    const cat = best((i) => i != value && !isNumeric(rows, i));
    return { cols, rows, value, cat: cat >= 0 ? cat : cols.findIndex((_, i) => i != value) };
};

/** A sentence that stands in for the chart: type, points, highest and lowest. */
const chartAlt = (r: Result) => {
    const { cols, rows, value, cat } = shape(r);
    if (value < 0) return "";
    const pts = rows.slice(0, CHART_POINTS).map((x) => ({ k: cat >= 0 ? String(x[cat] ?? "") : "", v: asNumber(x[value]) })).filter((p) => Number.isFinite(p.v));
    if (!pts.length) return "";
    const hi = pts.reduce((a, b) => (b.v > a.v ? b : a)),
        lo = pts.reduce((a, b) => (b.v < a.v ? b : a));
    return `Bar chart of ${label(cols[value]!.name)}${cat >= 0 ? ` by ${label(cols[cat]!.name)}` : ""}: ${pts.length} points. Highest: ${hi.k || "value"} (${$U.number.kpi(hi.v)}). Lowest: ${lo.k || "value"} (${$U.number.kpi(lo.v)}).`;
};

interface ViewAttrs extends BlockRef {
    preview?: boolean;
}

export const DataBlockView: m.ClosureComponent<ViewAttrs> = ({ attrs: first }) => {
    let res: Result | null = null,
        busy = true,
        failed = false,
        seq = 0,
        showTable = false;
    const colorStore = { stop: 0 } as VPTypeApp.ColorStore;
    let current: BlockRef = first;
    const run = async () => {
        const mine = ++seq;
        busy = true;
        failed = false;
        m.redraw();
        try {
            const r = await load(current);
            if (mine == seq) res = r;
        } catch {
            if (mine == seq) failed = true;
        }
        if (mine == seq) busy = false;
        m.redraw();
    };
    void run();

    const grid = (r: Result) => {
        // compact: the first columns only (Open in Explorer has the rest)
        const all = r.columns ?? [],
            cols = all.slice(0, MAX_COLUMNS),
            rows = r.rows ?? [];
        return (
            <div data-block-table-wrap tabindex="0" role="region" aria-label={`${current.title || "Data"} table`}>
                <table data-block-table>
                    <caption class="vp:sr-only">{current.title}</caption>
                    <thead>
                        <tr>
                            {cols.map((c) => (
                                <th scope="col">{label(c.name)}</th>
                            ))}
                        </tr>
                    </thead>
                    <tbody>
                        {rows.map((row) => (
                            <tr>
                                {cols.map((_, i) => (
                                    <td data-num={isNumeric(rows, i)}>{row[i] === null || row[i] === undefined ? "—" : isNumeric(rows, i) ? $U.number.kpi(asNumber(row[i])) : String(row[i])}</td>
                                ))}
                            </tr>
                        ))}
                    </tbody>
                </table>
                {r.truncated && <p data-block-note>Showing the first {r.rowCap} rows only.</p>}
                {all.length > cols.length && <p data-block-note>Showing the first {cols.length} of {all.length} columns.</p>}
            </div>
        );
    };

    const body = (r: Result) => {
        const { cols, rows, value, cat } = shape(r);
        if (current.display == "table" || showTable) return grid(r);
        if (value < 0 || !rows.length)
            return current.display == "kpi" ? (
                <div data-kpi-card role="group" aria-label={`${current.title}: no value`}>
                    <div data-kpi-body>
                        <span data-kpi-label>{current.title}</span>
                        <div data-kpi-value>
                            <b>—</b>
                        </div>
                    </div>
                </div>
            ) : (
                <p data-block-note>There is nothing to chart in this source.</p>
            );
        if (current.display == "kpi") {
            const text = $U.number.kpi(asNumber(rows[0]![value]));
            const name = label(cols[value]!.name);
            return (
                <div data-kpi-card role="group" aria-label={$U.number.kpiSentence(name, text, "", "")}>
                    <div data-kpi-body>
                        <span data-kpi-label title={name}>
                            {name}
                        </span>
                        <div data-kpi-value>
                            <b>{text}</b>
                        </div>
                    </div>
                </div>
            );
        }
        const pts = rows.slice(0, CHART_POINTS);
        const view = {
            type: "bar",
            dataset: {
                dimensions: [
                    { name: cat >= 0 ? label(cols[cat]!.name) : "Row", type: "ordinal" },
                    { name: label(cols[value]!.name), type: "number" },
                ],
                source: pts.map((x, i) => [cat >= 0 ? String(x[cat] ?? "") : String(i + 1), asNumber(x[value])]),
            },
        } as unknown as VPTypeData.ChartView;
        return (
            <section data-block-chart>
                <p data-block-alt>{chartAlt(r)}</p>
                <div data-chart-panel style={`height: ${Math.min(480, 240 + pts.length * 12)}px`}>
                    {m(ChartBoard, { option: $U.chart.buildOption({ colorStore, view }) })}
                </div>
                <button type="button" data-block-toggle class="vp:btn vp:btn-ghost vp:btn-xs" onclick={() => (showTable = true)}>
                    Show as table
                </button>
            </section>
        );
    };

    return {
        onbeforeupdate: ({ attrs }) => {
            // the result does not depend on how it is shown: only another source runs the query again
            const other = attrs.table != current.table || attrs.product != current.product;
            if (attrs.display != current.display) showTable = false;
            current = attrs;
            if (other) void run();
        },
        view: ({ attrs }) => {
            current = attrs;
            const r = res;
            return (
                <div data-data-block data-display={attrs.display} data-state={busy && !r ? "loading" : failed || r?.status == "error" ? "error" : (r?.status ?? "loading")}>
                    {busy && !r ? (
                        m(KpiSkeleton)
                    ) : failed || !r || r.status == "error" ? (
                        m(KpiError, { onretry: run })
                    ) : r.status == "no-access" ? (
                        <p data-block-notice role="note">
                            <i class="vp:i-[solar--lock-keyhole-linear]" aria-hidden="true" /> {r.message}
                        </p>
                    ) : r.status == "deleted" ? (
                        <p data-block-notice role="note">
                            <i class="vp:i-[solar--trash-bin-minimalistic-linear]" aria-hidden="true" /> {r.message}
                        </p>
                    ) : (
                        <>
                            {attrs.title && <h4 data-block-title>{attrs.title}</h4>}
                            {body(r)}
                            <footer data-block-foot>
                                <span data-block-asof title={r.asOf}>
                                    As of {r.asOf ? new Date(r.asOf).toLocaleString([], { dateStyle: "medium", timeStyle: "medium" }) : ""}
                                </span>
                                <span data-block-cert data-cert={r.certification ?? "none"}>
                                    <i class="vp:i-[solar--verified-check-linear]" aria-hidden="true" /> {certLabel(r.certification)}
                                </span>
                                <button type="button" data-block-refresh class="vp:btn vp:btn-ghost vp:btn-xs" disabled={busy} onclick={run}>
                                    <i class="vp:i-[solar--refresh-linear]" aria-hidden="true" /> Refresh
                                </button>
                                {r.explorer && (
                                    <a
                                        data-block-explorer
                                        href={r.explorer}
                                        onclick={(e: Event) => {
                                            e.preventDefault();
                                            $V.routes.resolved.explorer = true;
                                            m.route.set(r.explorer!);
                                        }}
                                    >
                                        Open in Explorer
                                    </a>
                                )}
                            </footer>
                        </>
                    )}
                </div>
            );
        },
    };
};

// ---------- in the page ----------

/** The block as saved in the page: a reference plus links (the page's lineage reads the links). */
export const DataBlockNode = Node.create({
    name: "dataBlock",
    group: "block",
    atom: true,
    selectable: true,
    draggable: true,
    addAttributes() {
        return { table: { default: "" }, product: { default: null }, display: { default: "kpi" }, title: { default: "" } };
    },
    parseHTML() {
        return [
            {
                tag: "div[data-live-block]",
                getAttrs: (el) => ({
                    table: (el as HTMLElement).getAttribute("data-table") ?? "",
                    product: (el as HTMLElement).getAttribute("data-product"),
                    display: (el as HTMLElement).getAttribute("data-display") ?? "kpi",
                    title: (el as HTMLElement).getAttribute("data-title") ?? "",
                }),
            },
        ];
    },
    renderHTML({ node }) {
        const { table, product, display, title } = node.attrs as BlockRef;
        const links: Array<any> = [];
        if (product) links.push(["a", { href: `/products/${product}` }, title || "Data product"], " · ");
        links.push(["a", { href: `/repository/${encodeURIComponent(table)}` }, product ? "table" : title || "Data table"]);
        return [
            "div",
            { "data-live-block": "", "data-table": table, ...(product ? { "data-product": String(product) } : {}), "data-display": display, "data-title": title },
            ["span", { "data-live-kind": "" }, `Live data · ${DISPLAYS.find((d) => d[0] == display)?.[1] ?? display}: `],
            ...links,
        ];
    },
});

const mounted = new Set<HTMLElement>();
/** Turns each saved block in the shown page into a live one (run for the viewer who is looking). */
export const mountDataBlocks = (root: HTMLElement) => {
    for (const el of [...mounted])
        if (!root.contains(el)) {
            m.mount(el, null);
            mounted.delete(el);
        }
    root.querySelectorAll<HTMLElement>("div[data-live-block]").forEach((el) => {
        if (mounted.has(el)) return;
        mounted.add(el);
        const b: BlockRef = {
            table: el.getAttribute("data-table") ?? "",
            product: el.getAttribute("data-product"),
            display: (el.getAttribute("data-display") as BlockDisplay) ?? "kpi",
            title: el.getAttribute("data-title") ?? "",
        };
        // after this render pass: mounting inside a render hook would draw while the page is still drawing
        setTimeout(() => el.isConnected && m.mount(el, { view: () => m(DataBlockView, b) }), 0);
    });
};

// ---------- Insert > Data block ----------

type Hit = { key: string; name: string; sub: string; table?: string; product?: number };
type Pick = { title: string; table: string; product?: number };

interface DialogAttrs extends VPTypeApp.DialogAttributes {
    done: (b: BlockRef | null) => void;
}

const DataBlockDialog: m.ClosureComponent<DialogAttrs> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "large";
    let term = "",
        hits: Array<Hit> = [],
        searching = false,
        pick: Pick | null = null,
        tables: Array<{ name: string; table: string }> = [],
        display: BlockDisplay = "kpi",
        title = "",
        answered = false,
        token = 0;
    const finish = (b: BlockRef | null) => {
        if (answered) return;
        answered = true;
        attrs.done(b);
        $U.dialog.close(attrs);
    };
    const search = async () => {
        const mine = ++token;
        const q = term.trim();
        if (q.length < 2) {
            hits = [];
            searching = false;
            return m.redraw();
        }
        searching = true;
        m.redraw();
        const [products, catalog] = await Promise.all([
            $U.http.query<Array<{ id: number; name: string; kind: string }>>({ method: "GET", url: "/workiq/data/products", params: { q }, background: true }).catch(() => []),
            $U.http
                .query<Array<{ type: string; name: string; route: string; description?: string }>>({ method: "POST", url: "/workiq/search", body: { query: q, scope: "catalog" }, background: true })
                .catch(() => []),
        ]);
        if (mine != token) return;
        hits = [
            ...products.map((p) => ({ key: `p${p.id}`, name: p.name, sub: p.kind == "product" ? "Data product" : "Data asset", product: p.id })),
            ...catalog
                .filter((h) => h.route.startsWith("/repository/"))
                .map((h) => ({ key: `t${h.route}`, name: h.name, sub: "Table", table: decodeURIComponent(h.route.slice("/repository/".length).split(/[?#]/)[0]!) })),
        ].slice(0, 14);
        searching = false;
        m.redraw();
    };
    const choose = async (h: Hit) => {
        tables = [];
        if (h.table) {
            pick = { title: h.name, table: h.table };
        } else if (h.product) {
            const r = await $U.http
                .query<{ name: string; tables: Array<{ assetId: number; name: string; tableId: string }> }>({ method: "GET", url: "/workiq/data/products/:id/tables", params: { id: h.product }, background: true })
                .catch(() => null);
            tables = (r?.tables ?? []).map((t) => ({ name: t.name, table: t.tableId }));
            pick = tables[0] ? { title: h.name, table: tables[0].table, product: h.product } : null;
            if (!pick) $U.toast.open({ type: "error", message: "This data product has no table to show." });
        }
        title = pick?.title ?? "";
        hits = [];
        m.redraw();
    };
    return {
        onremove: () => answered || ((answered = true), attrs.done(null)),
        view: () => (
            <article data-data-block-dialog>
                <h3>Insert data block</h3>
                <p>Shows live numbers from a data product or table, run with each reader's own access. The page saves only the reference.</p>
                <label>
                    <span>Source</span>
                    <input
                        type="search"
                        data-block-search
                        placeholder="Search data products and tables"
                        value={term}
                        oncreate={({ dom }) => (dom as HTMLElement).focus()}
                        oninput={(e: Event) => ((term = (e.target as HTMLInputElement).value), void search())}
                    />
                </label>
                {searching && <p data-block-note>Searching…</p>}
                {!!hits.length && (
                    <ul data-block-hits role="listbox" aria-label="Sources">
                        {hits.map((h) => (
                            <li>
                                <button type="button" role="option" onclick={() => choose(h)}>
                                    <b>{h.name}</b>
                                    <small>{h.sub}</small>
                                </button>
                            </li>
                        ))}
                    </ul>
                )}
                {pick && (
                    <>
                        <div data-block-picked>
                            <b>{pick.title}</b>
                            {tables.length > 1 && (
                                <select
                                    aria-label="Table"
                                    onchange={(e: Event) => (pick = { ...pick!, table: (e.target as HTMLSelectElement).value })}
                                >
                                    {tables.map((t) => (
                                        <option value={t.table} selected={t.table == pick!.table}>
                                            {t.name}
                                        </option>
                                    ))}
                                </select>
                            )}
                        </div>
                        <fieldset data-block-display>
                            <legend>Show as</legend>
                            {DISPLAYS.map(([v, text, icon]) => (
                                <label>
                                    <input type="radio" name="block-display" checked={display == v} onchange={() => (display = v)} />
                                    <i class={icon} aria-hidden="true" /> {text}
                                </label>
                            ))}
                        </fieldset>
                        <label>
                            <span>Title</span>
                            <input type="text" value={title} oninput={(e: Event) => (title = (e.target as HTMLInputElement).value)} />
                        </label>
                        <div data-block-preview aria-label="Preview">
                            {m(DataBlockView, { key: pick.table, table: pick.table, product: pick.product, display, title, preview: true })}
                        </div>
                    </>
                )}
                <div data-ask-actions>
                    <button type="button" onclick={() => finish(null)}>
                        Cancel
                    </button>
                    <button
                        type="button"
                        data-primary
                        data-block-insert
                        disabled={!pick}
                        onclick={() => pick && finish({ table: pick.table, product: pick.product ?? null, display, title: title.trim() || pick.title })}
                    >
                        Insert
                    </button>
                </div>
            </article>
        ),
    };
};

/** Insert > Data block: pick a source and a display, preview it, insert. */
export const insertDataBlock = (editor: Editor) =>
    $U.dialog.open(DataBlockDialog, {
        done: (b: BlockRef | null) => {
            if (!b) return;
            editor.chain().focus().insertContent({ type: "dataBlock", attrs: { table: b.table, product: b.product ? String(b.product) : null, display: b.display, title: b.title } }).run();
        },
    } as any);
