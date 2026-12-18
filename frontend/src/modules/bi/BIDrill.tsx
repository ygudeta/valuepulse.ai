import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";
import { toFilterBody } from "@modules/bi/BIWidgetsFilter";

/**
 * Drill down through levels, the records behind a number, and export (PulseBI).
 *
 * The browser sends only the widget, the drill path (level and value pairs), page, sort, format and the board's filters.
 * The server rebuilds the query from the saved widget, runs it with the same board access (and the table and column
 * checks of the number popover), and answers with rows, a row cap note and a reconciliation of the records against the tile.
 */

type Step = { column: string; value: string };
type Level = { id: string; label: string; type?: string; fromModel?: boolean };
type Drill = {
    /** drill mode is on: a click on a mark opens its menu instead of filtering the board */
    active: boolean;
    levels: Array<Level>;
    /** the widget's own first dimension (level 0) */
    dimension: string;
    /** the level the next click goes to ("" = none: a click only offers records) */
    next: string;
    path: Array<Step>;
    /** the level whose values are drawn after each step (shownLevels[i] after path[0..i]) */
    shown: Array<string>;
    data: null | { level: string; columns: Array<string>; rows: Array<Array<any>>; truncated: boolean };
    pending: null | string;
    busy: boolean;
    error: string;
    note: string;
};

const states = new Map<string, Drill>();
let boardRef: VPTypeBI.BoardFull | null = null,
    filtersRef: Record<string, any> = {};

/** The grid hands over the board and the filters on screen every render, so menus and panels need no extra wiring. */
export const setDrillContext = (board: VPTypeBI.BoardFull, filters?: Record<string, any>) => {
    boardRef = board;
    filtersRef = filters ?? {};
};

const url = (widget: { id: string }, tail: string) =>
    `${$V.api.endpoints.root}/bi/${encodeURIComponent(String(boardRef?.id))}/widgets/${encodeURIComponent(widget.id)}/${tail}`;

const call = async (widget: { id: string }, tail: string, body: Record<string, any>) => {
    const res = await fetch(url(widget, tail), {
        method: "POST",
        credentials: "include",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ filters: toFilterBody(filtersRef), ...body }),
    });
    return res;
};

const messageOf = async (res: Response, fallback: string) => {
    try {
        const json = await res.clone().json();
        return String(json?.message || fallback);
    } catch {
        return fallback;
    }
};

export const drillOf = (widget: { id: string }) => states.get(widget.id);
export const drillActive = (widget: { id: string }) => !!states.get(widget.id)?.active;
export const drillKey = (widget: { id: string }) => {
    const s = states.get(widget.id);
    return s?.active ? `${s.path.length}:${s.shown.join(">")}:${s.data ? s.data.rows.length : "-"}` : "";
};
/** Saved widgets with a data query of their own can be drilled, shown as records and exported. */
export const canDrill = (widget: any) =>
    !!boardRef?.id && !widget?._temp?.new && !!(widget?.query || widget?.queryTemplate) && !!widget?.id;

// ---- address: the drilled state is in the URL, so a link opens the same view under the reader's own permissions ----

const writeUrl = () => {
    try {
        const u = new URL(location.href);
        const entries = [...states.entries()]
            .filter(([, s]) => s.active)
            .map(([id, s]) => `${id}.${btoa(unescape(encodeURIComponent(JSON.stringify({ p: s.path, l: s.shown, n: s.next }))))}`);
        entries.length ? u.searchParams.set("drill", entries.join(";")) : u.searchParams.delete("drill");
        history.replaceState(history.state, "", u);
    } catch {
        /* the view still works without the address */
    }
};

/** A drilled link opened: every widget in it is put back where it was. */
export const restoreDrill = (board: VPTypeBI.BoardFull, widgets: Array<any>) => {
    let raw: string | null = null;
    try {
        raw = new URL(location.href).searchParams.get("drill");
    } catch {
        return;
    }
    if (!raw) return;
    for (const part of raw.split(";")) {
        const [id, enc] = part.split(".");
        const widget = widgets.find((w) => w.id == id);
        if (!widget || !enc || states.has(id)) continue;
        try {
            const saved = JSON.parse(decodeURIComponent(escape(atob(enc))));
            setDrillContext(board, filtersRef);
            void start(widget, saved);
        } catch {
            /* a damaged link opens the board as it is */
        }
    }
};

// ---- drill down ----

const blank = (): Drill => ({
    active: true,
    levels: [],
    dimension: "",
    next: "",
    path: [],
    shown: [],
    data: null,
    pending: null,
    busy: true,
    error: "",
    note: "",
});

const firstFree = (s: Drill) => {
    const used = new Set([...s.path.map((p) => p.column.toLowerCase()), ...s.shown.map((l) => l.toLowerCase()), s.dimension.toLowerCase()]);
    return s.levels.find((l) => !used.has(l.id.toLowerCase()))?.id ?? "";
};

const start = async (widget: any, saved?: { p: Array<Step>; l: Array<string>; n: string }) => {
    const s = blank();
    states.set(widget.id, s);
    m.redraw();
    try {
        const res = await call(widget, "drill/levels", {});
        if (!res.ok) {
            s.error = await messageOf(res, $L.l14227);
            s.levels = [];
        } else {
            const json = await res.json();
            s.levels = json.levels ?? [];
            s.dimension = json.dimension?.id ?? "";
            if (!s.dimension) s.error = $L.l14227;
        }
        if (!s.error && saved?.p?.length) {
            s.path = saved.p;
            s.shown = saved.l ?? [];
            s.next = saved.n ?? "";
            await load(widget, s);
        } else s.next = firstFree(s);
    } catch {
        s.error = $L.l14227;
    }
    s.busy = false;
    writeUrl();
    m.redraw();
};

export const startDrill = (widget: any) => start(widget);

export const stopDrill = (widget: { id: string }) => {
    states.delete(widget.id);
    writeUrl();
    m.redraw();
};

const load = async (widget: any, s: Drill) => {
    const level = s.shown[s.path.length - 1];
    const res = await call(widget, "drill", { path: s.path, level });
    if (!res.ok) {
        s.error = await messageOf(res, $L.l14227);
        s.data = null;
        return false;
    }
    const json = await res.json();
    s.data = { level, columns: json.columns ?? [], rows: json.rows ?? [], truncated: !!json.truncated };
    s.error = "";
    return true;
};

const currentLevel = (s: Drill) => (s.path.length == 0 ? s.dimension : s.shown[s.path.length - 1]);

/** A click on a mark of a chart that is being drilled: its menu opens (drill into the next level, or see its records). */
export const onDrillMark = (widget: { id: string }, value: unknown) => {
    const s = states.get(widget.id);
    if (!s || s.busy || value === undefined || value === null || value === "") return;
    s.pending = String(value);
    m.redraw();
};

const drillInto = async (widget: any, s: Drill) => {
    if (s.pending === null || !s.next) return;
    const step = { column: currentLevel(s), value: s.pending };
    const before = { path: s.path, shown: s.shown, next: s.next };
    s.path = [...s.path, step];
    s.shown = [...s.shown, s.next];
    s.pending = null;
    s.busy = true;
    m.redraw();
    if (!(await load(widget, s))) {
        // the level is refused or failed: stay where we were, with the reason shown
        [s.path, s.shown, s.next] = [before.path, before.shown, before.next];
    } else {
        s.next = firstFree(s);
        writeUrl();
    }
    s.busy = false;
    m.redraw();
};

const goTo = async (widget: any, s: Drill, depth: number) => {
    s.pending = null;
    s.path = s.path.slice(0, depth);
    s.shown = s.shown.slice(0, depth);
    s.error = "";
    s.busy = depth > 0;
    if (depth == 0) s.data = null;
    s.next = firstFree(s);
    writeUrl();
    m.redraw();
    if (depth > 0) await load(widget, s);
    s.busy = false;
    m.redraw();
};

/** The chart the drilled level draws (the widget's own chart shows until the first mark is drilled into). */
export const drillOption = (widget: { id: string }): any | null => {
    const s = states.get(widget.id);
    if (!s?.active || !s.data || s.path.length == 0) return null;
    const { columns, rows } = s.data;
    return {
        tooltip: { trigger: "axis" },
        legend: columns.length > 2 ? { top: 0 } : undefined,
        grid: { left: 12, right: 16, top: columns.length > 2 ? 32 : 16, bottom: 8, containLabel: true },
        xAxis: { type: "category", data: rows.map((r) => String(r[0] ?? "—")), axisLabel: { rotate: rows.length > 8 ? 30 : 0 } },
        yAxis: { type: "value" },
        series: columns.slice(1).map((name, i) => ({ type: "bar", name, data: rows.map((r) => Number(r[i + 1])) })),
    };
};

/** The bar above a drilled chart: breadcrumb, the next level, the clicked mark's menu. */
export const drillBar = (widget: any): m.Children => {
    const s = states.get(widget.id);
    if (!s?.active) return null;
    const crumbs = [$L.l14204, ...s.path.map((p) => p.value)];
    const used = new Set([...s.path.map((p) => p.column.toLowerCase()), ...s.shown.map((l) => l.toLowerCase()), s.dimension.toLowerCase()]);
    const choices = s.levels.filter((l) => !used.has(l.id.toLowerCase()) || l.id == s.next);
    const nextLabel = s.levels.find((l) => l.id == s.next)?.label ?? s.next;
    return (
        <div data-drill-bar class="vp:flex vp:flex-wrap vp:items-center vp:gap-2 vp:px-1 vp:pb-1 vp:text-xs" onclick={(e: Event) => e.stopPropagation()}>
            <nav aria-label={$L.l14221} data-drill-crumbs class="vp:flex vp:flex-wrap vp:items-center vp:gap-1">
                {crumbs.map((c, i) => [
                    i > 0 && <span aria-hidden="true">&gt;</span>,
                    i < crumbs.length - 1 ? (
                        <button type="button" data-drill-crumb={i} class="vp:link vp:link-primary" onclick={() => goTo(widget, s, i)}>
                            {c}
                        </button>
                    ) : (
                        <span data-drill-crumb={i} aria-current="location" class="vp:font-semibold">
                            {c}
                        </span>
                    ),
                ])}
            </nav>
            {!s.error && !!s.levels.length && (
                <label class="vp:ml-auto vp:flex vp:items-center vp:gap-1">
                    <span>{$L.l14205}</span>
                    <select
                        data-drill-level
                        class="vp:select vp:select-xs"
                        value={s.next}
                        onchange={(e: Event) => ((s.next = (e.target as HTMLSelectElement).value), m.redraw())}
                    >
                        {choices.map((l) => (
                            <option value={l.id} selected={l.id == s.next}>
                                {l.label}
                            </option>
                        ))}
                        <option value="" selected={s.next == ""}>
                            {$L.l14206}
                        </option>
                    </select>
                </label>
            )}
            <button type="button" data-drill-stop class="vp:btn vp:btn-ghost vp:btn-xs" onclick={() => stopDrill(widget)}>
                {$L.l14208}
            </button>
            {s.busy && <span aria-live="polite">…</span>}
            {!!s.error && (
                <p role="alert" data-drill-error class="vp:w-full vp:text-error">
                    {s.error}
                </p>
            )}
            {s.data?.truncated && <p class="vp:w-full">{$L.l14228.replace("%n%", "500")}</p>}
            {s.pending !== null ? (
                <div data-drill-mark-menu role="group" aria-label={s.pending} class="vp:flex vp:w-full vp:flex-wrap vp:items-center vp:gap-2 vp:rounded-md vp:border vp:border-base-content/10 vp:p-1.5">
                    <b>{s.pending}</b>
                    {!!s.next && (
                        <button type="button" data-drill-into class="vp:btn vp:btn-primary vp:btn-xs" onclick={() => drillInto(widget, s)}>
                            {$L.l14207.replace("%level%", nextLabel)}
                        </button>
                    )}
                    <button
                        type="button"
                        data-drill-records
                        class="vp:btn vp:btn-neutral vp:btn-xs"
                        onclick={() => {
                            const step = { column: currentLevel(s), value: s.pending as string };
                            s.pending = null;
                            openRecords(widget, [...s.path, step]);
                        }}
                    >
                        {$L.l14201}
                    </button>
                    <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" aria-label="×" onclick={() => ((s.pending = null), m.redraw())}>
                        ×
                    </button>
                </div>
            ) : (
                !s.error && !s.busy && <p class="vp:w-full vp:opacity-70">{$L.l14218}</p>
            )}
        </div>
    );
};

// ---- records ----

export const openRecords = (widget: any, path?: Array<Step>) => {
    const s = states.get(widget.id);
    return $U.dialog.open(BIRecords, { widget, path: path ?? s?.path ?? [] } as any);
};

interface RecordsAttrs extends VPTypeApp.DialogAttributes {
    widget: any;
    path: Array<Step>;
}

type RecordsResult = {
    columns: Array<string>;
    rows: Array<Array<any>>;
    page: number;
    pageSize: number;
    totalRows: number;
    cap: number;
    capped: boolean;
    note: string | null;
    sql: string;
    reconcile: { status: "match" | "mismatch" | "unknown"; records: number | null; tile: number | null; measure: string };
    source: null | { from: string; entity: string };
};

const num = (n: number | null | undefined) =>
    n === null || n === undefined ? "" : Number(n).toLocaleString(undefined, { maximumFractionDigits: 2 });

const filenameOf = (res: Response, fallback: string) => /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(res.headers.get("Content-Disposition") ?? "")?.[1] ?? fallback;

const saveFile = async (res: Response, fallback: string) => {
    const blob = await res.blob();
    const a = document.createElement("a");
    a.href = URL.createObjectURL(blob);
    a.download = decodeURIComponent(filenameOf(res, fallback));
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(a.href), 2000);
};

/** Export data on a widget's menu: the widget's own data as CSV or XLSX (no drill filter). */
export const exportWidget = async (widget: any, format: "csv" | "xlsx") => {
    try {
        const res = await call(widget, "export", { format });
        if (!res.ok) return $U.toast.open({ type: "error", message: await messageOf(res, $L.l14230) } as any);
        await saveFile(res, `${widget.name}.${format}`);
    } catch {
        $U.toast.open({ type: "error", message: $L.l14230 } as any);
    }
};

const BIRecords: m.ClosureComponent<RecordsAttrs> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "jumbo" as any;
    const { widget, path } = attrs;
    let result: RecordsResult | null = null,
        error = "",
        busy = true,
        page = 1,
        sort = "",
        dir: "asc" | "desc" = "asc";
    const body = () => ({ path, page, pageSize: 50, sort: sort || undefined, dir, debugTileOffset: Number(new URL(location.href).searchParams.get("drillMismatch")) || undefined }),
        fetchPage = async () => {
            busy = true;
            m.redraw();
            try {
                const res = await call(widget, "records", body());
                if (!res.ok) {
                    error = await messageOf(res, $L.l14219);
                    result = null;
                } else {
                    result = await res.json();
                    error = "";
                }
            } catch {
                error = $L.l14219;
            }
            busy = false;
            m.redraw();
        },
        download = async (format: "csv" | "xlsx") => {
            try {
                const res = await call(widget, "records/export", { ...body(), format });
                if (!res.ok) return $U.toast.open({ type: "error", message: await messageOf(res, $L.l14230) } as any);
                await saveFile(res, `records.${format}`);
            } catch {
                $U.toast.open({ type: "error", message: $L.l14230 } as any);
            }
        },
        openSql = async () => {
            if (!result) return;
            const name = `Records: ${widget.name}${path.length ? " · " + path.map((p) => p.value).join(" > ") : ""}`.slice(0, 120);
            try {
                const response = await $U.http.query<any>({
                    method: "POST",
                    url: $V.api.endpoints.explorer.collection,
                    body: { name, note: "", pinned: false, input: result.sql, source: result.source ?? { from: "", entity: "" } },
                });
                const query = (response?.data || response) as { id: string };
                $U.dialog.close(attrs);
                $V.routes.resolved.explorer = true;
                m.route.set($V.routes.list.explorer, { from: "query", entity: query.id });
            } catch {
                $U.toast.open({ type: "error", message: $L.l14230 } as any);
            }
        },
        sortBy = (column: string) => {
            dir = sort == column && dir == "asc" ? "desc" : "asc";
            sort = column;
            page = 1;
            void fetchPage();
        };
    void fetchPage();
    return {
        view: () => {
            const r = result,
                from = r ? (r.page - 1) * r.pageSize + 1 : 0,
                shown = r ? Math.min(r.totalRows, r.cap) : 0,
                to = r ? Math.min(from + r.rows.length - 1, shown) : 0,
                last = r ? r.page * r.pageSize >= shown : true;
            return (
                <article data-records-panel>
                    <header>
                        <h3 class="vp:text-xl">
                            {$L.l14222} {widget.name}
                            {!!path.length && <small class="vp:ml-2 vp:font-normal">{[$L.l14204, ...path.map((p) => p.value)].join(" > ")}</small>}
                        </h3>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <div class="vp:flex vp:flex-col vp:gap-2 vp:px-4">
                        {busy && !r && <p aria-live="polite">…</p>}
                        {!!error && (
                            <p role="alert" data-records-error class="vp:text-error">
                                {error}
                            </p>
                        )}
                        {r && (
                            <>
                                {/** the rows add up to the number on the tile, or a visible warning with both numbers */}
                                {r.reconcile.status == "match" && (
                                    <p data-reconcile="match" class="vp:font-semibold vp:text-success">
                                        {$L.l14209.replace("%n%", num(r.reconcile.records)).replace("%t%", num(r.reconcile.tile))}
                                    </p>
                                )}
                                {r.reconcile.status == "mismatch" && (
                                    <p role="alert" data-reconcile="mismatch" class="vp:font-semibold vp:text-error">
                                        {$L.l14210.replace("%n%", num(r.reconcile.records)).replace("%t%", num(r.reconcile.tile))}
                                    </p>
                                )}
                                {r.reconcile.status == "unknown" && (
                                    <p data-reconcile="unknown" class="vp:opacity-70">
                                        {$L.l14211.replace("%n%", num(r.reconcile.records))}
                                    </p>
                                )}
                                {r.note && (
                                    <p data-records-note role="note" class="vp:rounded-md vp:bg-warning/15 vp:px-2 vp:py-1">
                                        {r.note}
                                    </p>
                                )}
                                <div class="vp:max-h-[60vh] vp:overflow-auto">
                                    <table class="vp:table vp:table-pin-rows vp:table-xs" data-records-table>
                                        <thead>
                                            <tr>
                                                {r.columns.map((c) => (
                                                    <th aria-sort={sort == c ? (dir == "asc" ? "ascending" : "descending") : "none"}>
                                                        <button type="button" data-sort={c} class="vp:cursor-pointer vp:font-semibold" onclick={() => sortBy(c)}>
                                                            {c}
                                                            {sort == c ? (dir == "asc" ? " ▲" : " ▼") : ""}
                                                        </button>
                                                    </th>
                                                ))}
                                            </tr>
                                        </thead>
                                        <tbody>
                                            {r.rows.map((row) => (
                                                <tr>
                                                    {r.columns.map((_, i) => (
                                                        <td>{row[i] === null || row[i] === undefined ? "" : String(row[i])}</td>
                                                    ))}
                                                </tr>
                                            ))}
                                        </tbody>
                                    </table>
                                    {!r.rows.length && <p class="vp:p-3">{$L.l14220}</p>}
                                </div>
                                <div class="vp:flex vp:flex-wrap vp:items-center vp:gap-2">
                                    <button type="button" data-records-prev class="vp:btn vp:btn-sm" disabled={busy || page <= 1} aria-label={$L.l14214} onclick={() => (page--, fetchPage())}>
                                        ‹
                                    </button>
                                    <span data-records-range aria-live="polite">
                                        {$L.l14213.replace("%from%", num(r.rows.length ? from : 0)).replace("%to%", num(to)).replace("%total%", num(r.totalRows))}
                                    </span>
                                    <button type="button" data-records-next class="vp:btn vp:btn-sm" disabled={busy || last} aria-label={$L.l14215} onclick={() => (page++, fetchPage())}>
                                        ›
                                    </button>
                                    <span class="vp:ml-auto vp:flex vp:gap-2">
                                        <button type="button" data-records-csv class="vp:btn vp:btn-sm" onclick={() => download("csv")}>
                                            {$L.l14216}
                                        </button>
                                        <button type="button" data-records-xlsx class="vp:btn vp:btn-sm" onclick={() => download("xlsx")}>
                                            {$L.l14217}
                                        </button>
                                        <button type="button" data-records-sql class="vp:btn vp:btn-primary vp:btn-sm" onclick={openSql}>
                                            {$L.l14212}
                                        </button>
                                    </span>
                                </div>
                            </>
                        )}
                    </div>
                </article>
            );
        },
    };
};
