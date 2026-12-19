import m from "mithril";
import { $L } from "@core/locales";
import { rows as sqlRows, type Row } from "@elements/DataGrid/duck";
import {
    PIVOT_CAP,
    PIVOT_LIMIT,
    aggsFor,
    assemble,
    cardinalitySql,
    colItems,
    describeLayout,
    diffLayouts,
    distinctSql,
    drillWhere,
    emptyLayout,
    fitLayout,
    isDateType,
    matrix,
    pivotSql,
    rowItems,
    topSql,
    valueLabel,
    valuesSql,
    type DateBy,
    type Labels,
    type PivotAgg,
    type PivotColumn,
    type PivotField,
    type PivotLayout,
    type PivotModel,
} from "@elements/DataGrid/pivotModel";
import { xlsx } from "@elements/DataGrid/xlsx";

const t = (s: string, vars: Record<string, string | number>) =>
    Object.entries(vars).reduce((x, [k, v]) => x.replace(`%${k}%`, String(v)), s);
const L: Labels = {
    blank: $L.l13014,
    grand: $L.l13012,
    subtotal: $L.l13013,
    rowsCount: $L.l13010,
    of: $L.l13011,
    quarter: $L.l13049,
    aggs: {
        sum: $L.l13043,
        count: $L.l13044,
        countDistinct: $L.l13045,
        avg: $L.l13046,
        min: $L.l13047,
        max: $L.l13048,
    },
};
const nf = new Intl.NumberFormat(undefined, { maximumFractionDigits: 4 });
const show = (v: unknown) => (v === null || v === undefined ? "" : typeof v == "number" ? nf.format(v) : String(v));

export interface PivotAttrs {
    /** the DuckDB table of the result, its columns, whether more rows exist in the source, and the hooks to reach it */
    table: string;
    columns: Array<PivotColumn>;
    loaded: number;
    capped?: boolean;
    loading?: boolean;
    run?: number;
    remote?: (transform: string, limit: number) => Promise<Array<Row>>;
    /** the source's own SQL for a grid statement (read-only checked by the backend) */
    sourceSql?: (transform: string) => Promise<string>;
    /** the layout saved with the query (null: none) and told each time it changes */
    layout: PivotLayout | null | undefined;
    onLayout: (l: PivotLayout) => void;
    name?: string;
}

type Zone = "rows" | "cols" | "values";
interface Drill {
    title: string;
    rows: Array<Row>;
    count: number;
    cols: Array<string>;
    busy: boolean;
    error?: string;
}
interface Entry {
    by: "you" | "agent";
    at: Date;
    before: PivotLayout;
    after: PivotLayout;
    note?: string;
}

/** Rows, Columns and Values from the result's fields: computed in DuckDB here, or in the source on all rows. */
/**
 * The pivot on screen now (its result columns and layout), or null when the Pivot tab is not open. PulseIQ reads it, so
 * a request made while a pivot is open is answered as a change to this layout.
 */
let pivotInView: { columns: Array<PivotColumn>; layout: PivotLayout } | null = null;
export const pivotOnScreen = () => pivotInView;

/** hand an agent's layout to the open pivot: it shows in the layout history as an agent change, with Undo */
export const applyAgentLayout = (layout: PivotLayout, note?: string) =>
    window.dispatchEvent(new CustomEvent("vp-pivot-layout", { detail: { layout, note } }));

export const Pivot: m.ClosureComponent<PivotAttrs> = (init) => {
    let layout: PivotLayout = emptyLayout(),
        loadedFrom: PivotLayout | null | undefined = undefined,
        model: PivotModel | null = null,
        busy = false,
        error = "",
        notice = "",
        cap: { n: number; field: string } | null = null,
        runKey = "",
        totalKey = "",
        fitKey = "",
        /** the layout as saved or last changed here (the one shown leaves out fields this result does not have) */
        wanted: PivotLayout | null = null,
        version = 0,
        topValues: Array<string> | undefined,
        sqlText = "",
        sqlOpen = false,
        total = 0,
        drill: Drill | null = null,
        drillFrom: HTMLElement | null = null,
        filterFor: string | null = null,
        filterChoices: Array<{ v: string | null; c: number }> = [],
        filterPick = new Set<string | null>(),
        history: Array<Entry> = [];
    let a = init.attrs;

    const sourceMode = () => !!a.capped && !!a.remote;
    const src = () => (sourceMode() ? "__vp_source__" : `"${a.table.replace(/"/g, '""')}"`);
    /**
     * Runs a statement in DuckDB or in the source. Some sources write unquoted aliases in capitals (Snowflake, Oracle),
     * so the pivot's own result columns are read by lowercase name; `raw` keeps the source's names (the cell's rows).
     */
    const exec = async (sql: string, limit = PIVOT_LIMIT, raw = false): Promise<Array<Row>> => {
        const out = await (sourceMode() ? a.remote!(sql, limit) : sqlRows(sql));
        return raw || !sourceMode() ? out : out.map((r) => Object.fromEntries(Object.entries(r).map(([k, v]) => [k.toLowerCase(), v])));
    };
    const typeOf = (f: string) => a.columns.find((c) => c.name == f)?.type ?? "";

    /** a layout change by you or an agent: kept in the history, saved with the query */
    const change = (next: PivotLayout, by: "you" | "agent" = "you", note?: string) => {
        const before = layout;
        if (JSON.stringify(before) == JSON.stringify(next)) return;
        history = [...history.slice(-19), { by, at: new Date(), before, after: next, note }];
        layout = wanted = next;
        notice = "";
        a.onLayout(layout);
        void compute();
        m.redraw();
    };
    const setLayout = (mut: (l: PivotLayout) => void, by: "you" | "agent" = "you") => {
        const next: PivotLayout = JSON.parse(JSON.stringify(layout));
        mut(next);
        change(next, by);
    };
    const onAgent = (e: Event) => {
        const d = (e as CustomEvent).detail as { layout?: PivotLayout; note?: string } | undefined;
        if (d?.layout) change(fitLayout({ ...emptyLayout(), ...d.layout }, a.columns).layout, "agent", d.note);
    };

    /** which part of the layout the query depends on (sorting and collapsing happen on the rows already read) */
    const keyOf = () =>
        JSON.stringify([a.table, a.run, a.loaded, a.capped, !!a.loading, layout.rows, layout.cols, layout.values, layout.top, layout.filters]);

    const compute = async () => {
        if (a.layout === undefined) return; // the saved layout is still being read
        const key = keyOf();
        if (key == runKey) return;
        runKey = key;
        const v = ++version;
        error = "";
        cap = null;
        model = null;
        sqlText = "";
        if (a.loading || !layout.values.length) {
            busy = false;
            m.redraw();
            return;
        }
        busy = true;
        m.redraw();
        try {
            // the source's row count, asked once per result (not on every layout change)
            const tk = `${a.table}|${a.run}|${a.loaded}|${sourceMode()}`;
            if (tk != totalKey) {
                total = sourceMode() ? Number((await exec(`SELECT count(*) AS n FROM ${src()}`, 1))[0]?.n ?? 0) : a.loaded;
                totalKey = tk;
            }
            topValues = undefined;
            if (layout.top) {
                const f = layout.cols.find((c) => c.name == layout.top!.field);
                if (f) topValues = (await exec(topSql(layout, f, layout.top.n, src()), layout.top.n)).map((r) => String(r.v));
            }
            if (layout.cols.length) {
                const n = Number((await exec(cardinalitySql(layout, src(), topValues), 1))[0]?.n ?? 0);
                if (v != version) return;
                if (n > PIVOT_CAP) {
                    const d = (await exec(distinctSql(layout, src()), 1))[0] ?? {};
                    let wide = 0;
                    layout.cols.forEach((_, j) => {
                        if (Number(d[`__d${j}`]) > Number(d[`__d${wide}`])) wide = j;
                    });
                    cap = { n, field: layout.cols[wide]!.name };
                    busy = false;
                    return m.redraw();
                }
            }
            sqlText = pivotSql(layout, a.columns, src(), topValues);
            const data = await exec(sqlText);
            if (v != version) return;
            if (data.length >= PIVOT_LIMIT) throw new Error(t($L.l13052, { n: PIVOT_LIMIT.toLocaleString() }));
            model = assemble(layout, data);
            busy = false;
        } catch (e) {
            if (v != version) return;
            error = String((e as Error)?.message ?? e);
            busy = false;
        }
        m.redraw();
    };

    const adopt = () => {
        // the saved layout arrives once (null: none saved)
        if (a.layout !== loadedFrom) {
            loadedFrom = a.layout;
            if (a.layout) wanted = a.layout;
            fitKey = "";
        }
        // a run with other columns shows the layout without the fields that no longer exist, and says so; the saved
        // layout keeps them (a passing run with other columns must not erase it), until the layout is changed here
        const ck = JSON.stringify(a.columns.map((c) => [c.name, c.type]));
        if (wanted && ck != fitKey && a.columns.length) {
            fitKey = ck;
            const fit = fitLayout(wanted, a.columns);
            layout = fit.layout;
            notice = fit.dropped.length ? `${$L.l13053} ${fit.dropped.join(", ")}` : "";
        }
    };

    // ------------------------------------------------------------ the field list and zones

    const fieldLabel = (f: PivotField) =>
        f.by ? `${f.name} · ${f.by == "year" ? $L.l13028 : f.by == "quarter" ? $L.l13029 : $L.l13030}` : f.name;
    const place = (zone: Zone, name: string, from?: Zone) =>
        setLayout((l) => {
            if (zone == "values") {
                if (name === "") l.values.push({ field: "", agg: "count" });
                else l.values.push({ field: name, agg: aggsFor(typeOf(name)).includes("sum") ? "sum" : "count" });
            } else {
                // a field is in Rows or Columns once
                if (from && from != "values") l[from] = l[from].filter((f) => f.name != name);
                l.rows = l.rows.filter((f) => f.name != name);
                l.cols = l.cols.filter((f) => f.name != name);
                l[zone].push({ name });
            }
            delete l.sort;
        });
    const drop = (zone: Zone) => (e: DragEvent) => {
        e.preventDefault();
        const raw = e.dataTransfer?.getData("text/plain");
        if (!raw) return;
        try {
            const d = JSON.parse(raw) as { name: string; from?: Zone };
            if (zone == "values" && d.from && d.from != "values") return;
            place(zone, d.name, d.from);
        } catch {
            /* not a field */
        }
    };
    const drag = (name: string, from?: Zone) => (e: DragEvent) => e.dataTransfer?.setData("text/plain", JSON.stringify({ name, from }));

    const openFilter = async (field: string) => {
        filterFor = field;
        filterChoices = [];
        filterPick = new Set(layout.filters?.[field] ?? []);
        m.redraw();
        try {
            const r = await exec(valuesSql(layout, field, src()), 200);
            filterChoices = r.map((x) => ({ v: x.v === null || x.v === undefined ? null : String(x.v), c: Number(x.c) }));
        } catch (e) {
            error = String((e as Error)?.message ?? e);
        }
        m.redraw();
    };

    const fieldList = () => (
        <section data-pivot-fields aria-label={$L.l13060}>
            <h3>{$L.l13002}</h3>
            <ul>
                <li draggable="true" ondragstart={drag("")}>
                    <span>{$L.l13010}</span>
                    <button type="button" aria-label={t($L.l13009, { f: $L.l13010 })} title={t($L.l13009, { f: $L.l13010 })} onclick={() => place("values", "")}>
                        Σ
                    </button>
                </li>
                {a.columns.map((c) => (
                    <li draggable="true" ondragstart={drag(c.name)}>
                        <span title={c.type}>{c.name}</span>
                        <button type="button" aria-label={t($L.l13007, { f: c.name })} title={t($L.l13007, { f: c.name })} onclick={() => place("rows", c.name)}>
                            R
                        </button>
                        <button type="button" aria-label={t($L.l13008, { f: c.name })} title={t($L.l13008, { f: c.name })} onclick={() => place("cols", c.name)}>
                            C
                        </button>
                        <button type="button" aria-label={t($L.l13009, { f: c.name })} title={t($L.l13009, { f: c.name })} onclick={() => place("values", c.name)}>
                            V
                        </button>
                    </li>
                ))}
            </ul>
        </section>
    );

    const dimChip = (zone: "rows" | "cols", f: PivotField, i: number) => (
        <li draggable="true" ondragstart={drag(f.name, zone)} key={`${zone}-${f.name}`}>
            <span>{fieldLabel(f)}</span>
            {isDateType(typeOf(f.name)) && (
                <select
                    aria-label={`${$L.l13026}: ${f.name}`}
                    value={f.by ?? ""}
                    onchange={(e: Event) =>
                        setLayout((l) => {
                            const by = (e.target as HTMLSelectElement).value as DateBy | "";
                            if (by) l[zone][i]!.by = by;
                            else delete l[zone][i]!.by;
                            delete l.sort;
                        })
                    }
                >
                    <option value="">{$L.l13027}</option>
                    <option value="year">{$L.l13028}</option>
                    <option value="quarter">{$L.l13029}</option>
                    <option value="month">{$L.l13030}</option>
                </select>
            )}
            <button type="button" aria-label={t($L.l13024, { f: f.name })} title={t($L.l13024, { f: f.name })} onclick={() => openFilter(f.name)}>
                ⏷
            </button>
            <button
                type="button"
                aria-label={`${$L.l13025} ${f.name}`}
                title={$L.l13025}
                onclick={() => setLayout((l) => (l[zone].splice(i, 1), delete l.sort))}
            >
                ×
            </button>
        </li>
    );

    const zones = () => (
        <div data-pivot-zones>
            {(["rows", "cols"] as const).map((z) => (
                <section data-pivot-zone={z} aria-label={z == "rows" ? $L.l13003 : $L.l13004} ondragover={(e: DragEvent) => e.preventDefault()} ondrop={drop(z)}>
                    <h3>{z == "rows" ? $L.l13003 : $L.l13004}</h3>
                    <ul>{layout[z].map((f, i) => dimChip(z, f, i))}</ul>
                    {!layout[z].length && <small>{$L.l13006}</small>}
                </section>
            ))}
            <section data-pivot-zone="values" aria-label={$L.l13005} ondragover={(e: DragEvent) => e.preventDefault()} ondrop={drop("values")}>
                <h3>{$L.l13005}</h3>
                <ul>
                    {layout.values.map((v, i) => (
                        <li key={`v-${i}-${v.field}`}>
                            <span>{v.field === "" ? $L.l13010 : v.field}</span>
                            {v.field !== "" && (
                                <select
                                    aria-label={`${$L.l13061}: ${v.field}`}
                                    value={v.agg}
                                    onchange={(e: Event) => setLayout((l) => ((l.values[i]!.agg = (e.target as HTMLSelectElement).value as PivotAgg), delete l.sort))}
                                >
                                    {aggsFor(typeOf(v.field)).map((g) => (
                                        <option value={g}>{L.aggs[g]}</option>
                                    ))}
                                </select>
                            )}
                            <button type="button" aria-label={`${$L.l13025} ${valueLabel(v, L)}`} title={$L.l13025} onclick={() => setLayout((l) => (l.values.splice(i, 1), delete l.sort))}>
                                ×
                            </button>
                        </li>
                    ))}
                </ul>
                {!layout.values.length && <small>{$L.l13006}</small>}
            </section>
        </div>
    );

    // ------------------------------------------------------------ the table

    const sortBy = (colId: string, vi: number) =>
        setLayout((l) => {
            const s = l.sort;
            if (s && s.colId == colId && s.vi == vi) s.dir == "DESC" ? (l.sort = { colId, vi, dir: "ASC" }) : delete l.sort;
            else l.sort = { colId, vi, dir: "DESC" };
        });
    const ariaSort = (colId: string, vi: number) =>
        layout.sort && layout.sort.colId == colId && layout.sort.vi == vi ? (layout.sort.dir == "DESC" ? "descending" : "ascending") : undefined;

    const openCell = async (e: Event, rowTexts: Array<string | null>, colTexts: Array<string | null>, vi: number, label: string) => {
        drillFrom = e.currentTarget as HTMLElement;
        drill = { title: label, rows: [], count: 0, cols: [], busy: true };
        m.redraw();
        const where = drillWhere(layout, rowTexts, colTexts, vi, topValues);
        try {
            const [c, r] = await Promise.all([
                exec(`SELECT count(*) AS n FROM ${src()} AS s${where}`, 1),
                exec(`SELECT * FROM ${src()} AS s${where} LIMIT 200`, 200, true),
            ]);
            drill = { title: label, rows: r, count: Number(c[0]?.n ?? 0), cols: r[0] ? Object.keys(r[0]) : a.columns.map((x) => x.name), busy: false };
        } catch (err) {
            drill = { title: label, rows: [], count: 0, cols: [], busy: false, error: String((err as Error)?.message ?? err) };
        }
        m.redraw();
        requestAnimationFrame(() => document.querySelector<HTMLElement>("[data-pivot-drill] button")?.focus());
    };
    const closeDrill = () => {
        drill = null;
        const f = drillFrom;
        m.redraw();
        requestAnimationFrame(() => f?.focus());
    };

    const table = () => {
        if (!model) return null;
        const cols = colItems(layout, model, L),
            rows = rowItems(layout, model, L),
            k = layout.values.length;
        const rowLabel = layout.rows.map((f) => f.name).join(" / ");
        const caption = `${$L.l13050}: ${describeLayout(layout)}`;
        const colHeads = layout.cols.length ? (
            <tr>
                <th scope="col" rowSpan={k > 1 ? 2 : 1}>
                    {rowLabel}
                </th>
                {cols.map((c) =>
                    k == 1 ? (
                        <th scope="col" aria-sort={ariaSort(c.id, 0)} data-kind={c.kind}>
                            <button type="button" title={$L.l13033} onclick={() => sortBy(c.id, 0)}>
                                {c.label}
                                {ariaSort(c.id, 0) ? (layout.sort!.dir == "DESC" ? " ↓" : " ↑") : ""}
                            </button>
                        </th>
                    ) : (
                        <th scope="colgroup" colSpan={k} data-kind={c.kind}>
                            {c.label}
                        </th>
                    ),
                )}
            </tr>
        ) : null;
        const valueHeads = (
            <tr>
                {!layout.cols.length && <th scope="col">{rowLabel}</th>}
                {cols.flatMap((c) =>
                    layout.values.map((v, vi) => (
                        <th scope="col" aria-sort={ariaSort(c.id, vi)} data-kind={c.kind}>
                            <button type="button" title={$L.l13033} onclick={() => sortBy(c.id, vi)}>
                                {valueLabel(v, L)}
                                {ariaSort(c.id, vi) ? (layout.sort!.dir == "DESC" ? " ↓" : " ↑") : ""}
                            </button>
                        </th>
                    )),
                )}
            </tr>
        );
        // one value across columns: the column heads themselves sort
        const singleSort = layout.cols.length > 0 && k == 1;
        return (
            <div data-pivot-scroll tabindex="0" role="region" aria-label={$L.l13001}>
                <table data-pivot-table>
                    <caption>{caption}</caption>
                    <thead>
                        {colHeads}
                        {!singleSort && valueHeads}
                    </thead>
                    <tbody>
                        {rows.map((r) => (
                            <tr data-kind={r.kind} key={r.id}>
                                <th scope="row" style={`padding-inline-start:${0.5 + Math.max(0, r.depth - 1) * 1.1}rem`}>
                                    {r.kind == "group" && (
                                        <button
                                            type="button"
                                            aria-expanded={r.collapsed ? "false" : "true"}
                                            aria-label={`${r.collapsed ? $L.l13034 : $L.l13035} ${r.label}`}
                                            onclick={() =>
                                                setLayout((l) => {
                                                    l.collapsed = l.collapsed.includes(r.id) ? l.collapsed.filter((x) => x != r.id) : [...l.collapsed, r.id];
                                                })
                                            }
                                        >
                                            {r.collapsed ? "▸" : "▾"}
                                        </button>
                                    )}
                                    {r.label}
                                </th>
                                {cols.flatMap((c) =>
                                    layout.values.map((v, vi) => {
                                        const val = model!.cells.get(`${r.id}|${c.id}`)?.[vi] ?? null;
                                        const label = `${r.kind == "grand" ? $L.l13012 : r.texts.map((x) => (x === null ? $L.l13014 : x)).join(" / ")}${c.label ? ` · ${c.label}` : ""} · ${valueLabel(v, L)}`;
                                        return (
                                            <td data-kind={c.kind} data-num={typeof val == "number"}>
                                                {val === null ? (
                                                    ""
                                                ) : (
                                                    <button type="button" title={$L.l13036} onclick={(e: Event) => openCell(e, r.texts, c.texts, vi, label)}>
                                                        {show(val)}
                                                    </button>
                                                )}
                                            </td>
                                        );
                                    }),
                                )}
                            </tr>
                        ))}
                    </tbody>
                </table>
            </div>
        );
    };

    const exportXlsx = () => {
        if (!model) return;
        const { header, body } = matrix(layout, model, L);
        const bytes = xlsx(a.name || $L.l13001, header, body);
        const url = URL.createObjectURL(new Blob([bytes as BlobPart], { type: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" }));
        const link = document.createElement("a");
        link.href = url;
        link.download = `${(a.name || "pivot").replace(/[^\w.-]+/g, "_")}.xlsx`;
        link.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    };

    const showSql = async () => {
        sqlOpen = !sqlOpen;
        if (sqlOpen && sourceMode() && a.sourceSql && sqlText) {
            try {
                sqlText = await a.sourceSql(pivotSql(layout, a.columns, "__vp_source__", topValues));
            } catch (e) {
                sqlText = String((e as Error)?.message ?? e);
            }
        }
        m.redraw();
    };

    const capMessage = () =>
        cap && (
            <div data-pivot-cap role="alert">
                <p>{t($L.l13021, { f: cap.field, n: cap.n.toLocaleString(), cap: PIVOT_CAP })}</p>
                <div>
                    <button type="button" class="vp:btn vp:btn-sm" onclick={() => setLayout((l) => (l.top = { field: cap!.field, n: 20 }))}>
                        {t($L.l13022, { n: 20 })}
                    </button>
                    <button
                        type="button"
                        class="vp:btn vp:btn-sm"
                        onclick={() => {
                            const f = cap!.field;
                            setLayout((l) => {
                                l.cols = l.cols.filter((c) => c.name != f);
                                l.rows.push({ name: f });
                                delete l.top;
                            });
                        }}
                    >
                        {t($L.l13023, { f: cap.field })}
                    </button>
                    <button type="button" class="vp:btn vp:btn-sm" onclick={() => openFilter(cap!.field)}>
                        {t($L.l13024, { f: cap.field })}
                    </button>
                </div>
            </div>
        );

    const filterPanel = () =>
        filterFor && (
            <aside data-pivot-filter role="dialog" aria-label={t($L.l13024, { f: filterFor })}>
                <h4>{t($L.l13024, { f: filterFor })}</h4>
                <small>{$L.l13059}</small>
                <ul>
                    {filterChoices.map((c) => (
                        <li>
                            <label>
                                <input
                                    type="checkbox"
                                    checked={filterPick.has(c.v)}
                                    onchange={(e: Event) => ((e.target as HTMLInputElement).checked ? filterPick.add(c.v) : filterPick.delete(c.v))}
                                />{" "}
                                {c.v === null ? $L.l13014 : c.v} <small>({c.c.toLocaleString()})</small>
                            </label>
                        </li>
                    ))}
                </ul>
                <div>
                    <button
                        type="button"
                        class="vp:btn vp:btn-sm vp:btn-primary"
                        onclick={() => {
                            const f = filterFor!;
                            filterFor = null;
                            setLayout((l) => {
                                l.filters = { ...(l.filters ?? {}) };
                                if (filterPick.size) l.filters[f] = [...filterPick];
                                else delete l.filters[f];
                                delete l.top;
                            });
                        }}
                    >
                        {$L.l13054}
                    </button>
                    <button
                        type="button"
                        class="vp:btn vp:btn-sm"
                        onclick={() => {
                            const f = filterFor!;
                            filterFor = null;
                            setLayout((l) => {
                                l.filters = { ...(l.filters ?? {}) };
                                delete l.filters[f];
                            });
                        }}
                    >
                        {$L.l13055}
                    </button>
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (filterFor = null)}>
                        {$L.l13038}
                    </button>
                </div>
            </aside>
        );

    const drillPanel = () =>
        drill && (
            <aside
                data-pivot-drill
                role="dialog"
                aria-label={$L.l13036}
                onkeydown={(e: KeyboardEvent) => e.key == "Escape" && (e.stopPropagation(), closeDrill())}
            >
                <header>
                    <h4>{$L.l13036}</h4>
                    <button type="button" onclick={closeDrill}>
                        {$L.l13038}
                    </button>
                </header>
                <p>
                    {drill.title} · <b>{t($L.l13037, { n: drill.count.toLocaleString() })}</b>
                    {drill.count > drill.rows.length ? ` · ${t($L.l13057, { n: drill.rows.length })}` : ""}
                </p>
                {drill.error && <p role="alert">{drill.error}</p>}
                {drill.busy && <p>{$L.l13051}</p>}
                {!drill.busy && !drill.error && (
                    <div data-pivot-scroll tabindex="0" role="region" aria-label={$L.l13062}>
                        <table>
                            <thead>
                                <tr>
                                    {drill.cols.map((c) => (
                                        <th scope="col">{c}</th>
                                    ))}
                                </tr>
                            </thead>
                            <tbody>
                                {drill.rows.map((r) => (
                                    <tr>
                                        {drill!.cols.map((c) => (
                                            <td>{show(typeof r[c] == "bigint" ? Number(r[c]) : r[c] instanceof Date ? r[c].toISOString().slice(0, 10) : r[c])}</td>
                                        ))}
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                    </div>
                )}
            </aside>
        );

    const historyPanel = () =>
        !!history.length && (
            <details data-pivot-history>
                <summary>{$L.l13039}</summary>
                <ol>
                    {history
                        .slice()
                        .reverse()
                        .map((h, i) => (
                            <li>
                                <b>{h.by == "agent" ? $L.l13041 : $L.l13042}</b> · {h.at.toLocaleTimeString()}
                                {h.note ? ` · ${h.note}` : ""}
                                <ul>
                                    {diffLayouts(h.before, h.after).map((d) => (
                                        <li>{d}</li>
                                    ))}
                                </ul>
                                {i == 0 && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-xs"
                                        onclick={() => {
                                            const last = history[history.length - 1]!;
                                            history = history.slice(0, -1);
                                            layout = wanted = last.before;
                                            a.onLayout(layout);
                                            void compute();
                                        }}
                                    >
                                        {$L.l13040}
                                    </button>
                                )}
                            </li>
                        ))}
                </ol>
            </details>
        );

    return {
        oncreate: () => window.addEventListener("vp-pivot-layout", onAgent),
        onremove: () => {
            window.removeEventListener("vp-pivot-layout", onAgent);
            pivotInView = null;
        },
        view: ({ attrs }) => {
            a = attrs;
            pivotInView = { columns: a.columns, layout };
            adopt();
            void compute();
            const scope = sourceMode() ? t($L.l13015, { n: total.toLocaleString() }) : t($L.l13016, { n: a.loaded.toLocaleString() });
            return (
                <div data-pivot>
                    <div data-pivot-side>
                        {fieldList()}
                    </div>
                    <div data-pivot-main>
                        {zones()}
                        <div data-pivot-bar>
                            <span data-pivot-scope role="status">
                                {a.loading ? $L.l13058 : scope}
                            </span>
                            <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" onclick={showSql} disabled={!sqlText}>
                                {sqlOpen ? $L.l13018 : $L.l13017}
                            </button>
                            {model && (
                                <>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-ghost vp:btn-xs"
                                        onclick={() => setLayout((l) => (l.collapsed = []))}
                                    >
                                        {$L.l13031}
                                    </button>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-ghost vp:btn-xs"
                                        onclick={() =>
                                            setLayout((l) => {
                                                l.collapsed = rowItems(layout, model!, L)
                                                    .filter((r) => r.kind == "group")
                                                    .map((r) => r.id);
                                            })
                                        }
                                    >
                                        {$L.l13032}
                                    </button>
                                    <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" data-pivot-export onclick={exportXlsx}>
                                        {$L.l13019}
                                    </button>
                                </>
                            )}
                        </div>
                        {sqlOpen && sqlText && <pre data-pivot-sql>{sqlText}</pre>}
                        {notice && <p data-pivot-notice role="status">{notice}</p>}
                        {!layout.values.length && !a.loading && <p data-pivot-empty>{$L.l13020}</p>}
                        {busy && <p role="status">{$L.l13051}</p>}
                        {error && (
                            <p data-pivot-error role="alert">
                                {$L.l13056} {error}
                            </p>
                        )}
                        {capMessage()}
                        {!busy && table()}
                        {historyPanel()}
                    </div>
                    {filterPanel()}
                    {drillPanel()}
                </div>
            );
        },
    };
};
