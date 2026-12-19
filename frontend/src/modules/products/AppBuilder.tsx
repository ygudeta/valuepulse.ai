import m from "mithril";
import { $U } from "@core/utilities";
import { PageWrapper } from "@elements/PageWrapper";
import { actionsOf } from "@modules/products/OntologyActions";

/**
 * App builder: operational screens on a data product's ontology, without code (A32).
 * A person who builds arranges blocks (object table with filters, detail panel, metric tiles, chart, action button, text) on one object
 * type, previews the app (optionally as another person), publishes it to its own route and shares it with people who can already read the
 * product. Every block is read by the server as the person looking at it, so what is masked or hidden for them is never sent to the browser.
 * Blocks sit in one column in a fixed order (no free positioning). Keyboard and screen-reader operable.
 */
type Prop = { name: string; kind: "text" | "number" | "date" | "bool" };
type Filter = { property: string; op: string; value?: string };
type Tile = { label: string; filter?: Filter | null };
type Block = {
    id: string;
    type: "table" | "detail" | "tiles" | "chart" | "action" | "text";
    title: string;
    properties: Array<string>;
    filterProps: Array<string>;
    filters: Array<Filter>;
    tiles: Array<Tile>;
    property?: string | null;
    actionId?: string | null;
    label?: string | null;
    text?: string | null;
};
type Layout = { name: string; entity: string; blocks: Array<Block> };
type ActionState = { blockId: string; id: string; name: string; requiresApproval: boolean; enabled: boolean; reason?: string | null };
type View = {
    id: number;
    name: string;
    status: string;
    version?: number | null;
    entityId: string;
    entityName: string;
    layout: Layout;
    properties: Array<Prop>;
    actions: Array<ActionState>;
    notices: Array<string>;
    preview: boolean;
    viewAs?: { userId: number; name: string } | null;
    canEdit: boolean;
};
type Info = { id: number; name: string; entityId: string; entityName: string; status: string; version?: number | null; unpublished: boolean; route: string; mine: boolean; canEdit: boolean; sharedWith?: Array<{ userId: number; name: string }> | null };
type Person = { userId: number; name: string };
type BlockData = { blockId: string; type: string; table?: { total: number; skip: number; limit: number; columns: Array<string>; rows: Array<{ id: string; name: string; values: Array<unknown> }> }; detail?: { id: string; name: string; properties: Array<{ name: string; value: unknown }>; history: Array<any> }; tiles?: Array<{ label: string; value?: number | null; note?: string | null }>; chart?: { property: string; total: number; blank: number; other: number; buckets: Array<{ label: string; count: number }> }; notices?: Array<string> };
type RunItem = { id: string; action: string; object: string; status: string; requestedBy?: string; actorKind: string; requestedAt: string; decidedBy?: string; decidedAt?: string };

const PAGE = 10;
const BLOCKS: Array<[Block["type"], string]> = [
    ["table", "Object table with filters"],
    ["detail", "Detail panel for the selected row"],
    ["tiles", "Metric tiles"],
    ["chart", "Chart"],
    ["action", "Action button"],
    ["text", "Text"],
];
const TYPE_NAME = Object.fromEntries(BLOCKS) as Record<string, string>;
const unwrap = (r: any) => (r && !Array.isArray(r) && r.data !== undefined && Object.keys(r).length <= 2 ? r.data : r);
const call = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query({ url, method, background: true, ...(body === undefined ? {} : { body }) } as any).then((r: any) => unwrap(r) as T);
const errorText = (e: any) => e?.response?.message || e?.message || "Something went wrong.";
const base = (pid: string | number) => `/products/${pid}/apps`;
const when = (iso?: string | null) => (iso ? new Date(iso).toLocaleString() : "");
const btn = (label: string, onclick: () => void, extra: Record<string, unknown> = {}, cls = "") =>
    m("button", { type: "button", class: `vp:btn vp:btn-sm ${cls}`, onclick, ...extra }, label);
const cellText = (v: unknown) => (v == null || v === "" ? "" : String(v));

// ---------------------------------------------------------------------------------------------------------------- running an app

type RunnerAttrs = { productId: string | number; appId: number; preview?: boolean; viewAs?: number | null; onTitle?: (v: View) => void };

/** One app, as the person looking at it: the published copy, or the draft in a preview (optionally as someone else). */
export const AppRunner: m.ClosureComponent<RunnerAttrs> = ({ attrs: first }) => {
    let attrs = first; // refreshed on every redraw: the preview's "View as" changes it
    const pid = first.productId;
    let view: View | undefined,
        error = "",
        announce = "",
        selected: string | undefined,
        data = new Map<string, BlockData>(),
        blockError = new Map<string, string>(),
        filters = new Map<string, Record<string, string>>(),
        skips = new Map<string, number>(),
        asTable = new Set<string>(),
        history: Array<RunItem> = [],
        runFor: string | undefined,
        runValues: Record<string, string> = {},
        runReason = "",
        runMsg = "",
        runMsgFor = "",
        busy = false,
        loadedKey = "";
    const key = () => `${attrs.appId}|${attrs.preview ? 1 : 0}|${attrs.viewAs ?? ""}`;
    const q = () => `?preview=${attrs.preview ? "true" : "false"}${attrs.viewAs ? `&viewAs=${attrs.viewAs}` : ""}`;
    const propKind = (name: string) => view?.properties.find((p) => p.name == name)?.kind ?? "text";
    const reqFor = (b: Block, extra: Record<string, unknown> = {}) => {
        const f = filters.get(b.id) ?? {};
        return {
            preview: !!attrs.preview,
            viewAs: attrs.viewAs ?? null,
            skip: skips.get(b.id) ?? 0,
            limit: PAGE,
            filters: Object.entries(f).filter(([, v]) => v !== "").map(([property, value]) => ({ property, op: propKind(property) == "text" ? "contains" : "eq", value })),
            ...extra,
        };
    };
    const loadBlock = async (b: Block) => {
        try {
            const d = await call<BlockData>(`${base(pid)}/${attrs.appId}/blocks/${encodeURIComponent(b.id)}/data`, "POST", reqFor(b, b.type == "detail" ? { key: selected ?? null } : {}));
            data.set(b.id, d);
            blockError.delete(b.id);
        } catch (e) {
            blockError.set(b.id, errorText(e));
        }
        m.redraw();
    };
    const loadHistory = async () => {
        if (!view?.layout.blocks.some((b) => b.type == "action") || attrs.preview) return;
        try { history = await call<Array<RunItem>>(`${base(pid)}/${attrs.appId}/history`); } catch { history = []; }
        m.redraw();
    };
    const load = async () => {
        loadedKey = key();
        view = undefined; error = ""; data = new Map(); blockError = new Map(); selected = undefined; runFor = undefined; runMsg = "";
        m.redraw();
        try {
            view = await call<View>(`${base(pid)}/${attrs.appId}${q()}`);
            attrs.onTitle?.(view);
            announce = `${view.name} opened.`;
            m.redraw();
            await Promise.all(view.layout.blocks.filter((b) => ["table", "tiles", "chart"].includes(b.type)).map(loadBlock));
            await loadHistory();
        } catch (e) {
            error = errorText(e);
        }
        m.redraw();
    };
    const select = (id: string) => {
        selected = id;
        announce = `Selected ${id}.`;
        view?.layout.blocks.filter((x) => x.type == "detail").forEach(loadBlock);
        runMsg = "";
    };
    const applyFilters = (b: Block) => { skips.set(b.id, 0); loadBlock(b); view?.layout.blocks.filter((x) => x.type == "chart" || x.type == "tiles").forEach(loadBlock); };

    const startRun = (b: Block) => {
        runFor = b.id; runValues = {}; runReason = ""; runMsg = "";
    };
    const fieldsOf = (a: ActionState) => actionsOf(pid).actions.find((x) => x.id == a.id)?.fields ?? [];
    const doRun = async (b: Block) => {
        if (!selected) return;
        busy = true; runMsg = ""; runMsgFor = b.id;
        m.redraw();
        try {
            const r = await call<{ created: number; failed: number; items: Array<{ error?: string; status?: string }> }>(`${base(pid)}/${attrs.appId}/blocks/${encodeURIComponent(b.id)}/run`, "POST", { keys: [selected], values: runValues, reason: runReason || null });
            const item = r.items[0];
            runMsg = r.created > 0 ? (item?.status == "pending" ? "Sent for approval." : "Done.") : item?.error ?? "The action didn't run.";
            if (r.created > 0) runFor = undefined;
            announce = runMsg;
            await loadHistory();
            view?.layout.blocks.filter((x) => ["table", "detail", "tiles", "chart"].includes(x.type)).forEach(loadBlock);
        } catch (e) {
            runMsg = errorText(e);
        }
        busy = false;
        m.redraw();
    };

    const renderTable = (b: Block) => {
        const d = data.get(b.id)?.table;
        const f = filters.get(b.id) ?? {};
        const skip = skips.get(b.id) ?? 0;
        return [
            b.filterProps.length > 0 &&
                m("form", { class: "vp:flex vp:flex-wrap vp:gap-2 vp:items-end", "data-app-filters": b.id, onsubmit: (e: Event) => { e.preventDefault(); applyFilters(b); } },
                    b.filterProps.map((p) =>
                        m("label", { class: "vp:grid vp:gap-0.5 vp:text-sm" }, m("span", `${p}${propKind(p) == "text" ? " contains" : " is"}`),
                            m("input", { class: "vp:input vp:input-sm", "data-filter": p, value: f[p] ?? "", oninput: (e: Event) => filters.set(b.id, { ...f, [p]: (e.target as HTMLInputElement).value }) }))),
                    m("button", { type: "submit", class: "vp:btn vp:btn-sm" }, "Apply")),
            !d ? m("p", { class: "vp:text-sm vp:opacity-70" }, blockError.get(b.id) ?? "Loading…")
                : d.rows.length == 0 ? m("p", { class: "vp:text-sm" }, "No objects match.")
                : m("div", { class: "vp:overflow-x-auto", tabindex: 0, role: "region", "aria-label": `${b.title || "Objects"} (scrolls sideways)` }, m("table", { class: "vp:table vp:table-sm", "data-app-table": b.id },
                    m("caption", { class: "vp:sr-only" }, b.title || "Objects"),
                    m("thead", m("tr", [m("th", { scope: "col" }, "Object"), d.columns.map((c) => m("th", { scope: "col" }, c))])),
                    m("tbody", d.rows.map((r) =>
                        m("tr", { class: selected == r.id ? "vp:bg-base-200" : "", "data-row": r.id },
                            m("th", { scope: "row" }, m("button", { type: "button", class: "vp:link", "aria-pressed": selected == r.id ? "true" : "false", "data-select-row": r.id, onclick: () => select(r.id) }, r.name || r.id)),
                            r.values.map((v) => m("td", cellText(v)))))))),
            d && m("div", { class: "vp:flex vp:items-center vp:gap-2 vp:text-sm" },
                m("span", `${d.total.toLocaleString()} ${d.total == 1 ? "object" : "objects"}`),
                btn("Previous", () => { skips.set(b.id, Math.max(0, skip - PAGE)); loadBlock(b); }, { disabled: skip == 0 }),
                btn("Next", () => { skips.set(b.id, skip + PAGE); loadBlock(b); }, { disabled: skip + PAGE >= d.total })),
            (data.get(b.id)?.notices ?? []).map((n) => m("p", { class: "vp:text-sm vp:opacity-70" }, n)),
        ];
    };
    const renderBlock = (b: Block) => {
        const d = data.get(b.id);
        switch (b.type) {
            case "table": return renderTable(b);
            case "detail":
                return !selected ? m("p", { class: "vp:text-sm vp:opacity-70" }, "Select a row to see its details.")
                    : !d?.detail ? m("p", { class: "vp:text-sm vp:opacity-70" }, blockError.get(b.id) ?? "Loading…")
                    : m("div", { class: "vp:grid vp:gap-1", "data-app-detail": b.id }, m("h4", { class: "vp:font-semibold" }, d.detail.name),
                        m("dl", { class: "vp:grid vp:grid-cols-1 vp:gap-1" }, d.detail.properties.map((p) => m("div", m("dt", { class: "vp:text-xs vp:opacity-70" }, p.name), m("dd", cellText(p.value))))));
            case "tiles":
                return !d?.tiles ? m("p", { class: "vp:text-sm vp:opacity-70" }, blockError.get(b.id) ?? "Loading…")
                    : m("ul", { class: "vp:flex vp:flex-wrap vp:gap-3" }, d.tiles.map((t) => m("li", { class: "vp:border vp:rounded-box vp:p-3 vp:min-w-32", "data-tile": t.label },
                        m("div", { class: "vp:text-2xl vp:font-semibold" }, t.value == null ? "–" : t.value.toLocaleString()), m("div", { class: "vp:text-sm" }, t.label), t.note && m("div", { class: "vp:text-xs vp:opacity-70" }, t.note))));
            case "chart": {
                const c = d?.chart;
                if (!c) return m("p", { class: "vp:text-sm vp:opacity-70" }, blockError.get(b.id) ?? "Loading…");
                const max = Math.max(1, ...c.buckets.map((x) => x.count));
                return [
                    btn(asTable.has(b.id) ? "Show as chart" : "Show as table", () => (asTable.has(b.id) ? asTable.delete(b.id) : asTable.add(b.id)), { "data-chart-toggle": b.id }),
                    asTable.has(b.id)
                        ? m("table", { class: "vp:table vp:table-sm", "data-chart-table": b.id }, m("caption", { class: "vp:sr-only" }, `${c.property} counts`), m("thead", m("tr", [m("th", { scope: "col" }, c.property), m("th", { scope: "col" }, "Objects")])),
                            m("tbody", c.buckets.map((x) => m("tr", [m("td", x.label), m("td", String(x.count))]))))
                        : m("ul", { class: "vp:grid vp:gap-1", "aria-label": `Objects by ${c.property}`, "data-chart": b.id }, c.buckets.map((x) =>
                            m("li", { class: "vp:grid vp:grid-cols-[8rem_1fr_3rem] vp:gap-2 vp:items-center vp:text-sm" }, m("span", { class: "vp:truncate" }, x.label),
                                m("span", { class: "vp:bg-primary vp:h-3 vp:rounded", style: { width: `${Math.max(2, (x.count / max) * 100)}%` } }), m("span", String(x.count))))),
                ];
            }
            case "action": {
                const a = view?.actions.find((x) => x.blockId == b.id);
                const noRow = !selected;
                const off = !a || !a.enabled || !!attrs.preview;
                const reason = a && !a.enabled ? a.reason : attrs.preview ? "Preview only: actions run in the published app." : noRow ? "Select a row first." : "";
                return [
                    m("button", { type: "button", class: "vp:btn vp:btn-sm vp:btn-primary", "data-app-action": b.id, disabled: off || noRow, "aria-describedby": `reason-${b.id}`, onclick: () => startRun(b) }, b.label || b.title || a?.name || "Run"),
                    a?.requiresApproval && !off && m("span", { class: "vp:text-xs vp:ml-2" }, "Needs approval"),
                    reason && m("p", { id: `reason-${b.id}`, class: "vp:text-sm vp:opacity-80", "data-action-reason": b.id }, reason),
                    runFor == b.id && a && m("form", { class: "vp:grid vp:gap-2 vp:mt-2", "data-run-form": b.id, onsubmit: (e: Event) => { e.preventDefault(); doRun(b); } },
                        fieldsOf(a).map((f: any) => m("label", { class: "vp:grid vp:gap-0.5 vp:text-sm" }, m("span", f.label || f.column),
                            f.allowed?.length
                                ? m("select", { class: "vp:select vp:select-sm", required: f.required, value: runValues[f.column] ?? "", onchange: (e: Event) => (runValues[f.column] = (e.target as HTMLSelectElement).value) },
                                    m("option", { value: "" }, "—"), f.allowed.map((v: string) => m("option", { value: v }, v)))
                                : m("input", { class: "vp:input vp:input-sm", required: f.required, value: runValues[f.column] ?? "", oninput: (e: Event) => (runValues[f.column] = (e.target as HTMLInputElement).value) }))),
                        m("label", { class: "vp:grid vp:gap-0.5 vp:text-sm" }, m("span", "Reason (optional)"), m("input", { class: "vp:input vp:input-sm", value: runReason, oninput: (e: Event) => (runReason = (e.target as HTMLInputElement).value) })),
                        m("div", { class: "vp:flex vp:gap-2" }, m("button", { type: "submit", class: "vp:btn vp:btn-sm vp:btn-primary", disabled: busy, "data-run-send": b.id }, a.requiresApproval ? "Send for approval" : "Run"), btn("Cancel", () => (runFor = undefined)))),
                    runMsg && runMsgFor == b.id && m("p", { class: "vp:text-sm", role: "status", "data-run-message": true }, runMsg),
                ];
            }
            default:
                return m("p", { class: "vp:whitespace-pre-wrap", "data-app-text": b.id }, b.text ?? "");
        }
    };

    return {
        oninit: () => { load(); },
        onbeforeupdate: (v) => { attrs = v.attrs; if (loadedKey != key()) load(); },
        view: () => {
            if (error) return m("p", { class: "vp:text-error", role: "alert", "data-app-error": true }, error);
            if (!view) return m("p", { class: "vp:text-sm vp:opacity-70" }, "Opening the app…");
            const hasAction = view.layout.blocks.some((b) => b.type == "action");
            return m("div", { class: "vp:grid vp:grid-cols-1 vp:gap-3 vp:w-full vp:max-w-4xl vp:mx-auto", "data-app-view": view.id },
                m("p", { class: "vp:sr-only", role: "status", "aria-live": "polite" }, announce),
                (view.preview || view.viewAs) && m("p", { class: "vp:badge vp:badge-info vp:h-auto vp:py-1 vp:whitespace-normal", "data-app-banner": true },
                    view.viewAs ? `Preview as ${view.viewAs.name}: you see no more than they and you can see. Nothing is run.` : "Preview of the draft. Nothing is run."),
                view.notices.map((n) => m("p", { class: "vp:text-sm vp:opacity-80", "data-app-notice": true }, n)),
                view.layout.blocks.map((b) =>
                    m("section", { class: "vp:grid vp:gap-2 vp:border vp:rounded-box vp:p-3 vp:min-w-0", "data-block": b.id, "data-block-type": b.type, "aria-labelledby": `h-${b.id}` },
                        m("h3", { id: `h-${b.id}`, class: "vp:font-semibold" }, b.title || TYPE_NAME[b.type]), renderBlock(b))),
                hasAction && !view.preview && m("section", { class: "vp:grid vp:gap-2 vp:border vp:rounded-box vp:p-3", "data-app-history": true, "aria-labelledby": "h-history" },
                    m("h3", { id: "h-history", class: "vp:font-semibold" }, "Action history"),
                    history.length == 0 ? m("p", { class: "vp:text-sm" }, "Nothing has been run from this app yet.")
                        : m("div", { class: "vp:overflow-x-auto", tabindex: 0, role: "region", "aria-label": "Action history (scrolls sideways)" }, m("table", { class: "vp:table vp:table-sm" }, m("caption", { class: "vp:sr-only" }, "Actions run from this app"),
                            m("thead", m("tr", ["Action", "Object", "Status", "Who", "Approver", "When"].map((h) => m("th", { scope: "col" }, h)))),
                            m("tbody", history.map((r) => m("tr", { "data-history-row": r.id }, m("td", r.action), m("td", r.object), m("td", r.status),
                                m("td", `${r.requestedBy ?? ""} (${r.actorKind == "agent" ? "AI agent" : r.actorKind == "automation" ? "automation" : "person"})`), m("td", r.decidedBy ?? "–"), m("td", when(r.requestedAt)))))))));
        },
    };
};

/** The published app at its own route: /apps/<product>/<app>. */
export const AppPage: m.Component = {
    view: () => {
        const pid = m.route.param("product"), id = Number(m.route.param("id"));
        return m(PageWrapper, { className: "AppPage" },
            m("div", { class: "vp:mx-auto vp:w-full vp:max-w-5xl vp:grid vp:gap-3 vp:p-3 vp:content-start" }, m("h1", { class: "vp:text-xl vp:font-semibold", "data-app-title": true }, titleOf.get(id) ?? "App"),
                m(AppRunner, { productId: pid, appId: id, onTitle: (v: View) => { titleOf.set(id, v.name); document.title = v.name; } })));
    },
};
const titleOf = new Map<number, string>();

// ---------------------------------------------------------------------------------------------------------------- building an app

type EditorAttrs = { productId: string | number; appId: number; onBack: () => void; close: () => void };

const newBlock = (type: Block["type"], layout: Layout): Block => {
    const n = Math.max(0, ...layout.blocks.map((b) => Number(/^b(\d+)$/.exec(b.id)?.[1] ?? 0))) + 1;
    return { id: `b${n}`, type, title: TYPE_NAME[type], properties: [], filterProps: [], filters: [], tiles: type == "tiles" ? [{ label: "All objects" }] : [], property: null, actionId: null, label: null, text: type == "text" ? "" : null };
};

const AppEditor: m.ClosureComponent<EditorAttrs> = ({ attrs }) => {
    const pid = attrs.productId;
    let layout: Layout | undefined,
        name = "",
        props: Array<Prop> = [],
        options: Array<{ id: string; name: string; requiresApproval: boolean }> = [],
        info: Info | undefined,
        msg = "",
        error = "",
        dirty = false,
        panel: "" | "preview" | "versions" | "share" = "",
        versions: Array<{ number: number; publishedAt: string; publishedBy: string; current: boolean; blocks: number }> = [],
        candidates: Array<Person> = [],
        shares: Array<Person> = [],
        pick = new Set<number>(),
        people: Array<Person> = [],
        viewAs = 0,
        busy = "";
    const say = (t: string) => { msg = t; error = ""; m.redraw(); };
    const fail = (e: any) => { error = errorText(e); msg = ""; busy = ""; m.redraw(); };
    const loadInfo = async () => { info = (await call<Array<Info>>(base(pid))).find((a) => a.id == attrs.appId); };
    const load = async () => {
        try {
            const d = await call<View>(`${base(pid)}/${attrs.appId}/draft`);
            layout = d.layout; name = d.name; props = d.properties;
            options = (await call<{ actions: typeof options }>(`${base(pid)}/options?entity=${encodeURIComponent(d.entityId)}`)).actions;
            await loadInfo();
        } catch (e) { fail(e); }
        m.redraw();
    };
    const save = async (quiet = false) => {
        if (!layout) return false;
        busy = "save";
        try {
            await call(`${base(pid)}/${attrs.appId}`, "PUT", { name, layout: { ...layout, name } });
            dirty = false;
            await loadInfo();
            if (!quiet) say("Draft saved. People using the published app still see the published version.");
            busy = "";
            return true;
        } catch (e) { fail(e); return false; }
    };
    const publish = async () => {
        if (!(await save(true))) return;
        busy = "publish";
        try {
            info = await call<Info>(`${base(pid)}/${attrs.appId}/publish`, "POST");
            busy = "";
            say(`Published as version ${info.version}. It opens at ${info.route}.`);
        } catch (e) { fail(e); }
    };
    const move = (i: number, d: number) => {
        const b = layout!.blocks, j = i + d;
        if (j < 0 || j >= b.length) return;
        [b[i], b[j]] = [b[j], b[i]];
        dirty = true;
    };
    const toggle = (list: Array<string>, v: string) => (list.includes(v) ? list.filter((x) => x != v) : [...list, v]);
    const set = (fn: () => void) => { fn(); dirty = true; };
    const input = (label: string, value: string, on: (v: string) => void, extra: Record<string, unknown> = {}) =>
        m("label", { class: "vp:grid vp:gap-0.5 vp:text-sm" }, m("span", label), m("input", { class: "vp:input vp:input-sm", value, oninput: (e: Event) => set(() => on((e.target as HTMLInputElement).value)), ...extra }));
    const checks = (label: string, chosen: Array<string>, on: (v: string) => void) =>
        m("fieldset", { class: "vp:flex vp:flex-wrap vp:gap-x-3 vp:gap-y-1" }, m("legend", { class: "vp:text-sm vp:mb-1" }, label),
            props.map((p) => m("label", { class: "vp:flex vp:items-center vp:gap-1 vp:text-sm" }, m("input", { type: "checkbox", class: "vp:checkbox vp:checkbox-xs", checked: chosen.includes(p.name), onchange: () => set(() => on(p.name)) }), p.name)));
    const editBlock = (b: Block) => {
        const sel = (label: string, value: string, opts: Array<[string, string]>, on: (v: string) => void, extra: Record<string, unknown> = {}) =>
            m("label", { class: "vp:grid vp:gap-0.5 vp:text-sm" }, m("span", label), m("select", { class: "vp:select vp:select-sm", value, onchange: (e: Event) => set(() => on((e.target as HTMLSelectElement).value)), ...extra }, m("option", { value: "" }, "—"), opts.map(([v, t]) => m("option", { value: v, selected: v == value }, t))));
        return [
            input("Title", b.title, (v) => (b.title = v)),
            b.type == "table" && [checks("Columns (all you can see when none is chosen)", b.properties, (v) => (b.properties = toggle(b.properties, v))), checks("Filter boxes", b.filterProps, (v) => (b.filterProps = toggle(b.filterProps, v)))],
            b.type == "detail" && checks("Fields (all you can see when none is chosen)", b.properties, (v) => (b.properties = toggle(b.properties, v))),
            b.type == "chart" && sel("Count objects by", b.property ?? "", props.map((p) => [p.name, p.name]), (v) => (b.property = v || null), { "data-chart-property": true }),
            b.type == "action" && [sel("Action (existing actions of this product)", b.actionId ?? "", options.map((o) => [o.id, o.name + (o.requiresApproval ? " (needs approval)" : "")]), (v) => { b.actionId = v || null; if (!b.label) b.label = options.find((o) => o.id == v)?.name ?? null; }, { "data-action-pick": true }),
                options.length == 0 && m("p", { class: "vp:text-sm vp:opacity-70" }, "This object type has no actions yet. Actions are defined in the ontology."),
                input("Button label", b.label ?? "", (v) => (b.label = v))],
            b.type == "text" && m("label", { class: "vp:grid vp:gap-0.5 vp:text-sm" }, m("span", "Text"), m("textarea", { class: "vp:textarea vp:textarea-sm", rows: 3, value: b.text ?? "", oninput: (e: Event) => set(() => (b.text = (e.target as HTMLTextAreaElement).value)) })),
            b.type == "tiles" && m("div", { class: "vp:grid vp:gap-2" },
                b.tiles.map((t, i) => m("div", { class: "vp:flex vp:flex-wrap vp:gap-2 vp:items-end" },
                    input("Tile label", t.label, (v) => (t.label = v)),
                    sel("Only objects where", t.filter?.property ?? "", props.map((p) => [p.name, p.name]), (v) => (t.filter = v ? { property: v, op: "eq", value: t.filter?.value ?? "" } : null)),
                    t.filter && input("equals", t.filter.value ?? "", (v) => (t.filter!.value = v)),
                    btn("Remove tile", () => set(() => (b.tiles = b.tiles.filter((_, x) => x != i))), { "aria-label": `Remove tile ${t.label}` }))),
                b.tiles.length < 6 && m("div", btn("Add tile", () => set(() => b.tiles.push({ label: "All objects" })))))
        ];
    };
    const loadPeople = () => call<any>(`/users?limit=100`).then((r) => (people = (Array.isArray(r) ? r : r?.data ?? []).map((u: any) => ({ userId: Number(u.id), name: u.name ?? u.email }))), () => (people = [])).finally(m.redraw);
    const openPanel = async (p: typeof panel) => {
        panel = panel == p ? "" : p; error = ""; msg = "";
        try {
            if (panel == "versions") versions = await call(`${base(pid)}/${attrs.appId}/versions`);
            if (panel == "share") { [candidates, shares] = await Promise.all([call<Array<Person>>(`${base(pid)}/${attrs.appId}/candidates`), call<Array<Person>>(`${base(pid)}/${attrs.appId}/shares`)]); pick = new Set(); }
            if (panel == "preview") { if (dirty) await save(true); people.length || loadPeople(); }
        } catch (e) { fail(e); }
        m.redraw();
    };
    return {
        oninit: () => { load(); },
        view: () => {
            if (!layout) return error ? m("p", { class: "vp:text-error", role: "alert" }, error) : m("p", "Loading…");
            const L = layout;
            return m("div", { class: "vp:grid vp:gap-3", "data-app-editor": true },
                m("div", { class: "vp:flex vp:flex-wrap vp:items-center vp:gap-2" }, btn("← Apps", () => attrs.onBack(), { "data-back": true }),
                    m("span", { class: "vp:badge" }, info?.status ?? "Draft"), info?.unpublished && m("span", { class: "vp:badge vp:badge-warning", "data-unpublished": true }, "Unpublished changes"),
                    info?.version != null && m("span", { class: "vp:text-sm" }, `Version ${info.version}`)),
                input("App name", name, (v) => (name = v), { "data-app-name": true, maxlength: 200 }),
                m("ol", { class: "vp:grid vp:gap-2", "data-blocks": true }, L.blocks.map((b, i) =>
                    m("li", { key: b.id, class: "vp:border vp:rounded-box vp:p-3 vp:grid vp:gap-2", "data-edit-block": b.id, "data-block-type": b.type },
                        m("div", { class: "vp:flex vp:flex-wrap vp:items-center vp:gap-2" }, m("b", `${i + 1}. ${TYPE_NAME[b.type]}`),
                            btn("Move up", () => move(i, -1), { disabled: i == 0, "aria-label": `Move block ${i + 1} up` }), btn("Move down", () => move(i, 1), { disabled: i == L.blocks.length - 1, "aria-label": `Move block ${i + 1} down` }),
                            btn("Remove", () => set(() => (L.blocks = L.blocks.filter((x) => x != b))), { "aria-label": `Remove block ${i + 1}`, "data-remove-block": b.id })),
                        editBlock(b)))),
                m("div", { class: "vp:flex vp:flex-wrap vp:items-center vp:gap-2" }, m("span", { class: "vp:text-sm" }, "Add a block:"),
                    BLOCKS.map(([t, label]) => btn(label, () => set(() => L.blocks.push(newBlock(t, L))), { "data-add-block": t }))),
                m("div", { class: "vp:flex vp:flex-wrap vp:gap-2" },
                    btn("Save draft", () => save(), { disabled: !!busy, "data-save": true }, "vp:btn-primary"), btn("Preview", () => openPanel("preview"), { "data-preview": true }), btn("Publish", publish, { disabled: !!busy, "data-publish": true }),
                    btn("Versions", () => openPanel("versions"), { "data-versions": true }), btn("Share", () => openPanel("share"), { "data-share": true }),
                    btn("Delete app", async () => { if (confirm(`Delete “${name}”? Its published copy goes too.`)) { try { await call(`${base(pid)}/${attrs.appId}`, "DELETE"); attrs.onBack(); } catch (e) { fail(e); } } }, { "data-delete": true })),
                m("div", { role: "status", "aria-live": "polite" }, msg && m("p", { class: "vp:text-sm", "data-message": true }, msg)),
                error && m("p", { class: "vp:text-error", role: "alert", "data-error": true }, error),
                info?.version != null && m("p", { class: "vp:text-sm" }, "Opens at ", m("a", { class: "vp:link", href: info.route, "data-open-link": true, onclick: (e: Event) => { e.preventDefault(); attrs.close(); m.route.set(info!.route); } }, window.location.origin + info.route)),
                panel == "preview" && m("section", { class: "vp:grid vp:gap-2 vp:border vp:rounded-box vp:p-3", "data-panel": "preview", "aria-label": "Preview" },
                    m("label", { class: "vp:flex vp:flex-wrap vp:items-center vp:gap-2 vp:text-sm" }, m("span", "View as"),
                        m("select", { class: "vp:select vp:select-sm", "data-view-as": true, value: String(viewAs), onchange: (e: Event) => (viewAs = Number((e.target as HTMLSelectElement).value)) },
                            m("option", { value: "0" }, "Me"), people.map((p) => m("option", { value: String(p.userId), selected: p.userId == viewAs }, p.name)))),
                    m(AppRunner, { productId: pid, appId: attrs.appId, preview: true, viewAs: viewAs || null })),
                panel == "versions" && m("section", { class: "vp:grid vp:gap-2 vp:border vp:rounded-box vp:p-3", "data-panel": "versions" }, m("h3", { class: "vp:font-semibold" }, "Published versions"),
                    versions.length == 0 ? m("p", { class: "vp:text-sm" }, "Nothing has been published yet.")
                        : m("ul", versions.map((v) => m("li", { class: "vp:flex vp:flex-wrap vp:items-center vp:gap-2", "data-version": v.number },
                            m("span", `Version ${v.number} · ${v.blocks} blocks · ${v.publishedBy} · ${when(v.publishedAt)}`), v.current ? m("span", { class: "vp:badge" }, "Published now")
                                : btn("Restore", async () => { try { info = await call<Info>(`${base(pid)}/${attrs.appId}/versions/${v.number}/restore`, "POST"); versions = await call(`${base(pid)}/${attrs.appId}/versions`); say(`Version ${v.number} is published again (as version ${info.version}).`); } catch (e) { fail(e); } }, { "data-restore": v.number, "aria-label": `Restore version ${v.number}` }))))),
                panel == "share" && m("section", { class: "vp:grid vp:gap-2 vp:border vp:rounded-box vp:p-3", "data-panel": "share" }, m("h3", { class: "vp:font-semibold" }, "Share with people who can read this product"),
                    m("p", { class: "vp:text-sm vp:opacity-80" }, "Only people who can already read the product are listed. What each person sees in the app is still decided by their own access."),
                    shares.length > 0 && m("ul", { "data-shares": true }, shares.map((s) => m("li", { class: "vp:flex vp:items-center vp:gap-2" }, m("span", s.name),
                        btn("Stop sharing", async () => { try { await call(`${base(pid)}/${attrs.appId}/share/${s.userId}`, "DELETE"); shares = shares.filter((x) => x != s); candidates = [...candidates, s]; } catch (e) { fail(e); } m.redraw(); }, { "aria-label": `Stop sharing with ${s.name}` })))),
                    candidates.length == 0 ? m("p", { class: "vp:text-sm" }, "Nobody else can be added.")
                        : m("fieldset", { class: "vp:grid vp:gap-1", "data-candidates": true }, m("legend", { class: "vp:text-sm" }, "Add people"), candidates.map((c) =>
                            m("label", { class: "vp:flex vp:items-center vp:gap-2 vp:text-sm" }, m("input", { type: "checkbox", class: "vp:checkbox vp:checkbox-xs", checked: pick.has(c.userId), onchange: () => (pick.has(c.userId) ? pick.delete(c.userId) : pick.add(c.userId)) }), c.name))),
                    btn("Share", async () => { try { shares = await call(`${base(pid)}/${attrs.appId}/share`, "POST", { userIds: [...pick] }); candidates = candidates.filter((c) => !shares.some((s) => s.userId == c.userId)); pick = new Set(); say("Shared."); } catch (e) { fail(e); } }, { disabled: pick.size == 0, "data-share-send": true }, "vp:btn-primary")));
        },
    };
};

// ---------------------------------------------------------------------------------------------------------------- the list and the new-app flow

type PanelAttrs = { productId: string | number; canEdit: boolean } & Record<string, any>;

export const AppsPanel: m.ClosureComponent<PanelAttrs> = ({ attrs }) => {
    const dialog = attrs as any;
    dialog._screen.size = "big";
    const pid = attrs.productId;
    let screen: "list" | "new" | "edit" = "list",
        apps: Array<Info> = [],
        editing = 0,
        types: Array<{ id: string; shortId: string; name: string }> = [],
        entity = "",
        describe = "",
        draft: { layout: Layout; notes: Array<string> } | undefined,
        error = "",
        loading = true,
        busy = false;
    const fail = (e: any) => { error = errorText(e); busy = false; m.redraw(); };
    const refresh = async () => {
        try { apps = await call<Array<Info>>(base(pid)); } catch (e) { error = errorText(e); }
        loading = false;
        m.redraw();
    };
    const create = async (layout: Layout, name?: string) => {
        busy = true; error = "";
        try {
            const a = await call<Info>(base(pid), "POST", { name: name ?? layout.name, layout });
            draft = undefined; busy = false; editing = a.id; screen = "edit"; await refresh();
        } catch (e) { fail(e); }
    };
    const startNew = async () => {
        screen = "new"; error = ""; draft = undefined; describe = "";
        try {
            types = await call(`/products/${pid}/ontology/explore/types`);
            entity = types[0]?.shortId ?? "";
        } catch (e) { error = errorText(e); }
        m.redraw();
    };
    const suggest = async () => {
        busy = true; error = "";
        try { await create(await call<Layout>(`${base(pid)}/suggest?entity=${encodeURIComponent(entity)}`)); } catch (e) { fail(e); }
    };
    const doDescribe = async () => {
        busy = true; error = ""; draft = undefined;
        try {
            const d = await call<{ layout: Layout; notes: Array<string> }>(`${base(pid)}/describe`, "POST", { text: describe, entity });
            draft = d;
        } catch (e) { error = errorText(e); }
        busy = false;
        m.redraw();
    };
    refresh();
    return {
        view: () =>
            m("article", { class: "vp:grid vp:gap-3 vp:p-4 vp:content-start", "data-apps-panel": true },
                m("header", { class: "vp:flex vp:items-center vp:gap-2" }, m("h2", { class: "vp:text-lg vp:font-semibold vp:mr-auto" }, "Apps"),
                    btn("Close", () => $U.dialog.close(dialog), { "data-apps-close": true })),
                error && screen != "edit" && m("p", { class: "vp:text-error", role: "alert", "data-error": true }, error),
                screen == "edit" ? m(AppEditor, { productId: pid, appId: editing, onBack: () => { screen = "list"; error = ""; refresh(); }, close: () => $U.dialog.close(dialog) })
                : screen == "new" ? m("div", { class: "vp:grid vp:gap-3", "data-new-app": true },
                    m("div", btn("← Apps", () => (screen = "list"))),
                    m("h3", { class: "vp:font-semibold" }, "New app"),
                    m("label", { class: "vp:grid vp:gap-0.5 vp:text-sm vp:max-w-sm" }, m("span", "Object type"),
                        m("select", { class: "vp:select vp:select-sm", "data-entity": true, value: entity, onchange: (e: Event) => (entity = (e.target as HTMLSelectElement).value) },
                            types.map((t) => m("option", { value: t.shortId, selected: t.shortId == entity }, t.name)))),
                    m("div", btn("Start from a suggested layout", suggest, { disabled: !entity || busy, "data-suggest": true }, "vp:btn-primary"),
                        m("p", { class: "vp:text-sm vp:opacity-80" }, "A table with filters, a detail panel, a count tile, a chart and a button for each action of this object type.")),
                    m("form", { class: "vp:grid vp:gap-2", onsubmit: (e: Event) => { e.preventDefault(); doDescribe(); } },
                        m("label", { class: "vp:grid vp:gap-0.5 vp:text-sm" }, m("span", "Describe your app"),
                            m("textarea", { class: "vp:textarea vp:textarea-sm", rows: 3, maxlength: 1000, "data-describe": true, placeholder: "For example: a customer queue with a chart by status and a Flag button", value: describe, oninput: (e: Event) => (describe = (e.target as HTMLTextAreaElement).value) })),
                        m("div", m("button", { type: "submit", class: "vp:btn vp:btn-sm", disabled: !describe.trim() || busy, "data-describe-send": true }, "Draft my app"))),
                    draft && m("section", { class: "vp:grid vp:gap-2 vp:border vp:rounded-box vp:p-3", "data-draft": true, "aria-label": "Proposed app" },
                        m("h4", { class: "vp:font-semibold" }, "Proposed blocks (nothing is saved yet)"),
                        m("ol", { class: "vp:list-decimal vp:ml-5" }, draft.layout.blocks.map((b) => m("li", { "data-draft-block": b.type }, `${TYPE_NAME[b.type]}: ${b.title}${b.properties.length ? ` (${b.properties.join(", ")})` : ""}`))),
                        draft.notes.map((n) => m("p", { class: "vp:text-sm vp:opacity-80" }, n)),
                        m("div", { class: "vp:flex vp:gap-2" }, btn("Use this draft", () => create(draft!.layout), { disabled: busy, "data-use-draft": true }, "vp:btn-primary"), btn("Discard", () => (draft = undefined), { "data-discard-draft": true }))))
                : m("div", { class: "vp:grid vp:gap-3", "data-apps-list": true },
                    attrs.canEdit && m("div", btn("New", startNew, { "data-new": true }, "vp:btn-primary")),
                    loading ? m("p", "Loading…") : apps.length == 0 ? m("p", { class: "vp:text-sm" }, "No apps yet.")
                    : m("ul", { class: "vp:grid vp:gap-2" }, apps.map((a) => m("li", { class: "vp:flex vp:flex-wrap vp:items-center vp:gap-2 vp:border vp:rounded-box vp:p-2", "data-app": a.id },
                        m("b", { class: "vp:mr-auto" }, a.name), m("span", { class: "vp:text-sm" }, a.entityName),
                        m("span", { class: "vp:badge", "data-status": true }, a.status), a.unpublished && a.status == "Published" && m("span", { class: "vp:badge vp:badge-warning" }, "Unpublished changes"),
                        a.status == "Published" && btn("Open", () => { $U.dialog.close(dialog); m.route.set(a.route); }, { "data-open": a.id, "aria-label": `Open ${a.name}` }),
                        a.canEdit && btn("Edit", () => { editing = a.id; screen = "edit"; }, { "data-edit": a.id, "aria-label": `Edit ${a.name}` })))))),
    };
};

/** Header button of the product's ontology: opens the product's apps. */
export const AppsButton: m.Component<{ productId: string | number; canEdit: boolean }> = {
    view: ({ attrs }) =>
        m("button", { type: "button", class: "vp:btn vp:btn-sm", "data-apps-button": true, onclick: () => $U.dialog.open(AppsPanel, attrs as any) }, m("i", { class: "vp:i-[hugeicons--layout-03]" }), "Apps"),
};
