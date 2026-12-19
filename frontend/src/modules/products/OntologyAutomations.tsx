import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";
import { actionsOf } from "@modules/products/OntologyActions";

/**
 * Ontology automations (Palantir Automate / Fabric Activator style): a monitor reads one number from an entity's rows
 * on a schedule ("count of Flights cancelled for weather today"), compares it with a threshold and, when the condition
 * becomes true, emails the people to tell and can propose an action on the matching rows (approved as usual).
 */
type Filter = { column: string; op: string; values: Array<string> };
export type Automation = {
    _key?: string;
    name: string;
    description?: string | null;
    enabled: boolean;
    entityId: string;
    entityName?: string | null;
    filters: Array<Filter>;
    measure: string;
    column?: string | null;
    op: string;
    threshold: number;
    everyMinutes: number;
    mode: "change" | "always";
    notify: Array<number>;
    actionId?: string | null;
    actionValues?: Record<string, string | null> | null;
    createdBy?: string | null;
    lastRunAt?: string | null;
    lastValue?: number | null;
    lastFiredAt?: string | null;
    state?: "ok" | "firing" | "error" | null;
    lastError?: string | null;
};
type Run = {
    _key: string;
    automationId: string;
    at: string;
    trigger: string;
    value?: number | null;
    rows?: number | null;
    met: boolean;
    fired: boolean;
    condition?: string | null;
    sql?: string | null;
    sample: Array<Record<string, unknown>>;
    notified: Array<string>;
    proposed: Array<string>;
    durationMs: number;
    error?: string | null;
};
type Store = { automations: Array<Automation>; runs: Array<Run>; loading: boolean };
type Entity = VPTypeProducts.OntologyEntityNode;
type Preview = { value: number; rows: number; met: boolean; sql: string; sample: Array<Record<string, unknown>> };

const stores = new Map<string, Store>();
const url = (productId: string | number, path = "") => `/products/${productId}/ontology/automations${path}`;

export const automationsOf = (productId: string | number, refresh = false): Store => {
    const id = String(productId);
    let s = stores.get(id);
    if (!s || refresh) {
        s = s ?? { automations: [], runs: [], loading: true };
        stores.set(id, s);
        s.loading = true;
        $U.http
            .query<any>({ url: url(id), background: true } as any)
            .then((r: any) => {
                const d = r?.data ?? r;
                Object.assign(s!, { automations: d.automations ?? [], runs: d.runs ?? [] });
            })
            .catch(() => undefined)
            .finally(() => ((s!.loading = false), m.redraw()));
    }
    return s;
};

export const MEASURES: Array<[string, string]> = [
    ["count", $L.l5329],
    ["count_distinct", $L.l5330],
    ["sum", $L.l5331],
    ["avg", $L.l5332],
    ["min", $L.l5333],
    ["max", $L.l5334],
];
const COMPARE = [">", ">=", "<", "<=", "=", "!="];
const FILTER_OPS = ["=", "!=", "in", "not_in", ">", ">=", "<", "<=", "between"];
export const INTERVALS = [5, 15, 30, 60, 180, 360, 720, 1440];

export const every = (min: number) =>
    min < 60 ? $L.l5335.replace("%n%", String(min)) : min < 1440 ? $L.l5336.replace("%n%", String(min / 60)) : $L.l5337;
const num = (v?: number | null) =>
    v == null ? "—" : Number.isInteger(v) ? v.toLocaleString() : v.toLocaleString(undefined, { maximumFractionDigits: 2 });
const when = (iso?: string | null) => (iso ? new Date(iso).toLocaleString() : "");

/** "count of Flight where cancellation_code = B and flight_date = today > 100" */
export const describe = (a: Pick<Automation, "measure" | "column" | "filters" | "op" | "threshold" | "entityName">) => {
    const what =
        a.measure == "count"
            ? `${$L.l5329.toLowerCase()} (${a.entityName ?? ""})`
            : `${(MEASURES.find(([k]) => k == a.measure)?.[1] ?? a.measure).toLowerCase()} ${a.column ?? ""}`;
    const where = (a.filters ?? [])
        .filter((f) => f.column)
        .map((f) => `${f.column} ${f.op.replace("_", " ")} ${f.values.join(f.op == "between" ? " and " : ", ")}`)
        .join(" and ");
    return `${what}${where ? ` · ${where}` : ""} ${a.op} ${num(a.threshold)}`;
};

/** Values typed in one box: "a, b" for in / not in / between. */
export const splitValues = (op: string, text: string) =>
    op == "in" || op == "not_in" || op == "between"
        ? text
              .split(",")
              .map((x) => x.trim())
              .filter(Boolean)
        : [text.trim()];

const stateOf = (a: Automation) =>
    !a.enabled ? "paused" : a.state == "firing" ? "firing" : a.state == "error" ? "error" : "ok";
const stateLabel: Record<string, string> = { ok: $L.l5296, firing: $L.l5297, error: $L.l5298, paused: $L.l5299 };

/** Header button: "Automations" with the number currently alerting. */
export const OntologyAutomationsButton: m.Component<{
    productId: string | number;
    entities: Array<Entity>;
    canEdit: boolean;
}> = {
    view: ({ attrs }) => {
        const s = automationsOf(attrs.productId);
        const firing = s.automations.filter((a) => a.enabled && a.state == "firing").length;
        const broken = s.automations.filter((a) => a.state == "error").length;
        return (
            <button
                type="button"
                class="vp:btn vp:btn-sm"
                data-automations-button
                onclick={() => $U.dialog.open(OntologyAutomationsPanel, attrs)}
            >
                <i class="vp:i-[hugeicons--alarm-clock]" />
                {$L.l5293}
                {firing > 0 && <span class="vp:badge vp:badge-sm vp:badge-warning">{firing}</span>}
                {broken > 0 && <span class="vp:badge vp:badge-sm vp:badge-error">{broken}</span>}
            </button>
        );
    },
};

const blank = (entityId = ""): Automation => ({
    name: "",
    enabled: true,
    entityId,
    filters: [],
    measure: "count",
    column: null,
    op: ">",
    threshold: 0,
    everyMinutes: 60,
    mode: "change",
    notify: [],
    actionId: null,
    actionValues: null,
});

export const OntologyAutomationsPanel: m.ClosureComponent<
    VPTypeApp.DialogAttributes & { productId: string | number; entities: Array<Entity>; canEdit: boolean }
> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "big";
    let tab: "list" | "history" = "list",
        busy = "",
        error = "",
        draft: Automation | null = null,
        filterText: Array<string> = [],
        preview: Preview | null = null,
        people: Array<{ id: number; name: string; email?: string }> = [],
        peopleSearch = "";
    const store = () => automationsOf(attrs.productId, false);
    automationsOf(attrs.productId, true);
    const actions = () => actionsOf(attrs.productId, false).actions;
    if (attrs.canEdit)
        $U.http
            .query<any>({ url: "/users", params: { limit: 500 }, background: true } as any)
            .then((u: any) => {
                people = ((u?.data ?? u ?? []) as Array<any>)
                    .filter((x) => x.status != "inactive")
                    .map((x) => ({ id: Number(x.id), name: x.name, email: x.email }));
            })
            .catch(() => undefined)
            .finally(m.redraw);

    const entity = (id: string) => attrs.entities.find((e) => e.key == id);
    const columnsOf = (id: string) => entity(id)?.columns ?? [];
    const failed = (e: any) => (error = e?.response?.message || $L.l104);
    const refresh = () => automationsOf(attrs.productId, true);

    const body = (d: Automation) => ({
        ...d,
        filters: d.filters
            .map((f, i) => ({ ...f, values: splitValues(f.op, filterText[i] ?? "") }))
            .filter((f) => f.column && f.values.length),
        threshold: Number(d.threshold) || 0,
    });
    const edit = (a: Automation | null) => {
        draft = a ? JSON.parse(JSON.stringify(a)) : blank(attrs.entities[0]?.key ?? "");
        filterText = draft!.filters.map((f) => f.values.join(", "));
        preview = null;
        error = "";
    };
    const save = () => {
        if (!draft) return;
        busy = "save";
        error = "";
        const key = draft._key;
        $U.http
            .query({ url: url(attrs.productId, key ? `/${key}` : ""), method: key ? "PUT" : "POST", body: body(draft) } as any)
            .then(() => ((draft = null), $U.toast.open({ type: "success", message: $L.l5325 })))
            .catch(failed)
            .finally(() => ((busy = ""), refresh(), m.redraw()));
    };
    const runPreview = () => {
        if (!draft) return;
        busy = "preview";
        error = "";
        $U.http
            .query<any>({ url: url(attrs.productId, "/preview"), method: "POST", body: body(draft) } as any)
            .then((r: any) => (preview = r?.data ?? r))
            .catch(failed)
            .finally(() => ((busy = ""), m.redraw()));
    };
    const run = (a: Automation) => {
        busy = "run" + a._key;
        error = "";
        $U.http
            .query<any>({ url: url(attrs.productId, `/${a._key}/run`), method: "POST" } as any)
            .then((r: any) => {
                const d: Run = r?.data ?? r;
                $U.toast.open({
                    type: d.error ? "error" : d.met ? "warning" : "success",
                    message: d.error ?? `${a.name}: ${num(d.value)} · ${d.met ? $L.l5317 : $L.l5318}`,
                });
            })
            .catch(failed)
            .finally(() => ((busy = ""), refresh(), actionsOf(attrs.productId, true), m.redraw()));
    };
    const toggle = (a: Automation) => {
        busy = "toggle" + a._key;
        $U.http
            .query({ url: url(attrs.productId, `/${a._key}`), method: "PUT", body: { ...a, enabled: !a.enabled } } as any)
            .catch(failed)
            .finally(() => ((busy = ""), refresh(), m.redraw()));
    };
    const remove = (a: Automation) => {
        if (!confirm($L.l5326)) return;
        busy = "del" + a._key;
        $U.http
            .query({ url: url(attrs.productId, `/${a._key}`), method: "DELETE" } as any)
            .catch(failed)
            .finally(() => ((busy = ""), refresh(), m.redraw()));
    };

    const runRow = (r: Run, name?: string) => (
        <li data-run data-fired={String(r.fired)} data-error={String(!!r.error)}>
            <div data-run-head>
                {name && <b>{name}</b>}
                <span>{when(r.at)}</span>
                <small>{r.trigger == "manual" ? $L.l5339 : $L.l5338}</small>
                <em data-pill={r.error ? "failed" : r.fired ? "pending" : r.met ? "applied" : ""}>
                    {r.error ? $L.l5298 : r.fired ? $L.l5343 : r.met ? $L.l5317 : $L.l5344}
                </em>
            </div>
            {r.error ? (
                <small data-error>{r.error}</small>
            ) : (
                <small data-meta>
                    {r.condition}: <b>{num(r.value)}</b> · {num(r.rows)} rows · {(r.durationMs / 1000).toFixed(1)} s
                    {r.notified.length > 0 && ` · ${$L.l5323.replace("%who%", r.notified.join(", "))}`}
                    {r.proposed.length > 0 && ` · ${$L.l5324.replace("%n%", String(r.proposed.length))}`}
                </small>
            )}
            {r.sql && (
                <details>
                    <summary>{$L.l5340}</summary>
                    <pre>
                        <code>{r.sql}</code>
                    </pre>
                </details>
            )}
        </li>
    );

    const editor = (d: Automation) => {
        const cols = columnsOf(d.entityId);
        const entityActions = actions().filter((x) => x.entityId == d.entityId && x.enabled);
        const action = entityActions.find((x) => x.id == d.actionId);
        return (
            <form
                data-automation-editor
                onsubmit={(e: Event) => {
                    e.preventDefault();
                    save();
                }}
            >
                <label data-wide>
                    <span>{$L.l5328}</span>
                    <input
                        class="vp:input vp:input-sm"
                        required
                        maxlength={120}
                        value={d.name}
                        oninput={(e: InputEvent) => (d.name = (e.target as HTMLInputElement).value)}
                    />
                </label>
                <label>
                    <span>{$L.l5304}</span>
                    <select
                        class="vp:select vp:select-sm"
                        value={d.entityId}
                        onchange={(e: Event) => {
                            d.entityId = (e.target as HTMLSelectElement).value;
                            d.filters = [];
                            filterText = [];
                            d.column = null;
                            d.actionId = null;
                            d.actionValues = null;
                            preview = null;
                        }}
                    >
                        {attrs.entities.map((e) => (
                            <option value={e.key}>{e.name}</option>
                        ))}
                    </select>
                </label>
                <label>
                    <span>{$L.l5309}</span>
                    <select
                        class="vp:select vp:select-sm"
                        value={String(d.everyMinutes)}
                        onchange={(e: Event) => (d.everyMinutes = Number((e.target as HTMLSelectElement).value))}
                    >
                        {INTERVALS.map((n) => (
                            <option value={String(n)}>{every(n)}</option>
                        ))}
                    </select>
                </label>

                <fieldset data-wide data-filters>
                    <legend>
                        {$L.l5305} <small>{$L.l5306}</small>
                    </legend>
                    {d.filters.map((f, i) => (
                        <div data-filter>
                            <select
                                class="vp:select vp:select-sm"
                                aria-label={$L.l5341}
                                value={f.column}
                                onchange={(e: Event) => {
                                    f.column = (e.target as HTMLSelectElement).value;
                                    // a computed property is true or false: "is true" is the whole condition
                                    if (f.column.startsWith("computed:")) {
                                        f.op = "=";
                                        filterText[i] = "true";
                                    }
                                }}
                            >
                                <option value="" disabled>
                                    —
                                </option>
                                {cols.map((c) => (
                                    <option value={c.name}>{c.name}</option>
                                ))}
                                {(entity(d.entityId)?.computed ?? []).map((n) => (
                                    <option value={`computed:${n}`}>{n} (computed)</option>
                                ))}
                            </select>
                            <select
                                class="vp:select vp:select-sm"
                                value={f.op}
                                onchange={(e: Event) => (f.op = (e.target as HTMLSelectElement).value)}
                            >
                                {FILTER_OPS.map((o) => (
                                    <option value={o}>{o.replace("_", " ")}</option>
                                ))}
                            </select>
                            <input
                                class="vp:input vp:input-sm"
                                placeholder={f.op == "between" ? "today-7, today" : f.op.includes("in") ? "B, C" : "today"}
                                value={filterText[i] ?? ""}
                                oninput={(e: InputEvent) => (filterText[i] = (e.target as HTMLInputElement).value)}
                            />
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-square vp:btn-sm"
                                aria-label={$L.l045}
                                onclick={() => (d.filters.splice(i, 1), filterText.splice(i, 1))}
                            >
                                <i class={$A.icons.ui.delete} />
                            </button>
                        </div>
                    ))}
                    <button
                        type="button"
                        class="vp:btn vp:btn-ghost vp:btn-xs"
                        onclick={() => (d.filters.push({ column: "", op: "=", values: [] }), filterText.push(""))}
                    >
                        <i class={$A.icons.ui.plus} />
                        {$L.l5290}
                    </button>
                </fieldset>

                <label>
                    <span>{$L.l5307}</span>
                    <div class="vp:join">
                        <select
                            class="vp:join-item vp:select vp:select-sm"
                            value={d.measure}
                            onchange={(e: Event) => (d.measure = (e.target as HTMLSelectElement).value)}
                        >
                            {MEASURES.map(([k, l]) => (
                                <option value={k}>{l}</option>
                            ))}
                        </select>
                        {d.measure != "count" && (
                            <select
                                class="vp:join-item vp:select vp:select-sm"
                                aria-label={$L.l5341}
                                required
                                value={d.column ?? ""}
                                onchange={(e: Event) => (d.column = (e.target as HTMLSelectElement).value)}
                            >
                                <option value="" disabled>
                                    —
                                </option>
                                {cols.map((c) => (
                                    <option value={c.name}>{c.name}</option>
                                ))}
                            </select>
                        )}
                    </div>
                </label>
                <label>
                    <span>{$L.l5308}</span>
                    <div class="vp:join">
                        <select
                            class="vp:join-item vp:select vp:select-sm"
                            data-compare
                            value={d.op}
                            onchange={(e: Event) => (d.op = (e.target as HTMLSelectElement).value)}
                        >
                            {COMPARE.map((o) => (
                                <option value={o}>{o}</option>
                            ))}
                        </select>
                        <input
                            type="number"
                            step="any"
                            class="vp:join-item vp:input vp:input-sm"
                            value={String(d.threshold)}
                            oninput={(e: InputEvent) => (d.threshold = Number((e.target as HTMLInputElement).value))}
                        />
                    </div>
                </label>

                <label>
                    <span>{$L.l5342}</span>
                    <select
                        class="vp:select vp:select-sm"
                        value={d.mode}
                        onchange={(e: Event) => (d.mode = (e.target as HTMLSelectElement).value as Automation["mode"])}
                    >
                        <option value="change">{$L.l5311}</option>
                        <option value="always">{$L.l5312}</option>
                    </select>
                </label>
                <div data-notify>
                    <span>
                        {$L.l5310} <small>{$L.l5327}</small>
                    </span>
                    {/* chosen people as chips, then a search box with matches underneath */}
                    <div data-notify-box>
                        {d.notify.map((id) => {
                            const p = people.find((x) => x.id == id);
                            return (
                                <span data-chip title={p?.email}>
                                    {p?.name ?? `#${id}`}
                                    <button
                                        type="button"
                                        aria-label={$L.l045}
                                        onclick={() => (d.notify = d.notify.filter((x) => x != id))}
                                    >
                                        <i class="vp:i-[hugeicons--cancel-01]" />
                                    </button>
                                </span>
                            );
                        })}
                        <input
                            class="vp:input vp:input-sm"
                            placeholder={$L.l5345}
                            value={peopleSearch}
                            oninput={(e: InputEvent) => (peopleSearch = (e.target as HTMLInputElement).value)}
                        />
                    </div>
                    {peopleSearch.trim() && (
                        <ul data-notify-results>
                            {people
                                .filter((p) => !d.notify.includes(p.id))
                                .filter((p) =>
                                    `${p.name} ${p.email ?? ""}`.toLowerCase().includes(peopleSearch.trim().toLowerCase()),
                                )
                                .slice(0, 6)
                                .map((p) => (
                                    <li>
                                        <button
                                            type="button"
                                            onclick={() => ((d.notify = [...d.notify, p.id]), (peopleSearch = ""))}
                                        >
                                            <b>{p.name}</b>
                                            {p.email && <small>{p.email}</small>}
                                        </button>
                                    </li>
                                ))}
                        </ul>
                    )}
                </div>

                <label data-wide>
                    <span>{$L.l5313}</span>
                    <select
                        class="vp:select vp:select-sm"
                        value={d.actionId ?? ""}
                        onchange={(e: Event) => {
                            const v = (e.target as HTMLSelectElement).value;
                            d.actionId = v || null;
                            d.actionValues = v ? {} : null;
                        }}
                    >
                        <option value="">{$L.l5314}</option>
                        {entityActions.map((x) => (
                            <option value={x.id}>{x.name}</option>
                        ))}
                    </select>
                </label>
                {action?.fields.map((f) => (
                    <label>
                        <span>{f.label || f.column}</span>
                        {f.allowed?.length ? (
                            <select
                                class="vp:select vp:select-sm"
                                required={f.required}
                                value={d.actionValues?.[f.column] ?? ""}
                                onchange={(e: Event) =>
                                    (d.actionValues = { ...d.actionValues, [f.column]: (e.target as HTMLSelectElement).value })
                                }
                            >
                                <option value="" disabled>
                                    —
                                </option>
                                {f.allowed.map((v) => (
                                    <option value={v}>{v}</option>
                                ))}
                            </select>
                        ) : (
                            <input
                                class="vp:input vp:input-sm"
                                required={f.required}
                                value={d.actionValues?.[f.column] ?? ""}
                                oninput={(e: InputEvent) =>
                                    (d.actionValues = { ...d.actionValues, [f.column]: (e.target as HTMLInputElement).value })
                                }
                            />
                        )}
                    </label>
                ))}

                {preview && (
                    <div data-wide data-preview data-met={String(preview.met)}>
                        <p>
                            {$L.l5316
                                .replace("%value%", num(preview.value))
                                .replace("%rows%", num(preview.rows))
                                .replace("%met%", preview.met ? $L.l5317 : $L.l5318)}
                        </p>
                        <details>
                            <summary>{$L.l5340}</summary>
                            <pre>
                                <code>{preview.sql}</code>
                            </pre>
                        </details>
                    </div>
                )}
                <div data-wide class="vp:flex vp:gap-2">
                    <button type="submit" class="vp:btn vp:btn-primary vp:btn-sm" disabled={!!busy || !d.entityId}>
                        {busy == "save" && <i class={$A.icons.ui.spinnerRing} />}
                        {$L.l814}
                    </button>
                    <button type="button" class="vp:btn vp:btn-sm" disabled={!!busy || !d.entityId} onclick={runPreview}>
                        <i class={busy == "preview" ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--view]"} />
                        {$L.l5315}
                    </button>
                    <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={() => (draft = null)}>
                        {$L.l815}
                    </button>
                </div>
            </form>
        );
    };

    return {
        view: () => {
            const s = store();
            const names = new Map(s.automations.map((a) => [a._key, a.name]));
            return (
                <article class="OntologyActions OntologyAutomations">
                    <header>
                        <span data-icon>
                            <i class="vp:i-[hugeicons--alarm-clock]" />
                        </span>
                        <div>
                            <h3>{$L.l5293}</h3>
                            <small>{$L.l5294}</small>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <nav role="tablist" class="vp:tabs-border vp:tabs">
                        <button
                            type="button"
                            role="tab"
                            class={`vp:tab ${tab == "list" ? "vp:tab-active" : ""}`}
                            onclick={() => (tab = "list")}
                        >
                            {$L.l5293} <span class="vp:ml-1 vp:opacity-60">{s.automations.length}</span>
                        </button>
                        <button
                            type="button"
                            role="tab"
                            class={`vp:tab ${tab == "history" ? "vp:tab-active" : ""}`}
                            onclick={() => (tab = "history")}
                        >
                            {$L.l5301} <span class="vp:ml-1 vp:opacity-60">{s.runs.length}</span>
                        </button>
                    </nav>
                    <div data-body>
                        {error && <div class="vp:alert vp:text-sm vp:alert-error">{error}</div>}
                        {tab == "history" ? (
                            !s.runs.length ? (
                                <p data-empty>{$L.l5303}</p>
                            ) : (
                                <ol data-runs>{s.runs.map((r) => runRow(r, names.get(r.automationId)))}</ol>
                            )
                        ) : draft ? (
                            editor(draft)
                        ) : (
                            [
                                s.loading && !s.automations.length ? (
                                    <p class="vp:h-32 vp:skeleton vp:rounded-box" />
                                ) : !s.automations.length ? (
                                    <p data-empty>{$L.l5302}</p>
                                ) : (
                                    <ol data-automations>
                                        {s.automations.map((a) => {
                                            const st = stateOf(a);
                                            return (
                                                <li data-automation data-state={st}>
                                                    <div data-run-head>
                                                        <b>{a.name}</b>
                                                        <span>{a.entityName}</span>
                                                        <em data-pill={st}>{stateLabel[st]}</em>
                                                    </div>
                                                    <small data-condition>{describe(a)}</small>
                                                    <small data-meta>
                                                        {every(a.everyMinutes)}
                                                        {a.lastRunAt &&
                                                            ` · ${$L.l5321.replace("%when%", when(a.lastRunAt)).replace("%value%", num(a.lastValue))}`}
                                                        {a.lastFiredAt && ` · ${$L.l5322.replace("%when%", when(a.lastFiredAt))}`}
                                                        {a.actionId &&
                                                            ` · ⚡ ${actions().find((x) => x.id == a.actionId)?.name ?? a.actionId}`}
                                                    </small>
                                                    {a.lastError && <small data-error>{a.lastError}</small>}
                                                    {attrs.canEdit && (
                                                        <div data-run-actions>
                                                            <button
                                                                type="button"
                                                                class="vp:btn vp:btn-sm"
                                                                disabled={!!busy}
                                                                onclick={() => run(a)}
                                                            >
                                                                <i
                                                                    class={
                                                                        busy == "run" + a._key
                                                                            ? $A.icons.ui.spinnerRing
                                                                            : "vp:i-[hugeicons--play]"
                                                                    }
                                                                />
                                                                {$L.l5300}
                                                            </button>
                                                            <button
                                                                type="button"
                                                                class="vp:btn vp:btn-ghost vp:btn-sm"
                                                                disabled={!!busy}
                                                                onclick={() => edit(a)}
                                                            >
                                                                <i class={$A.icons.ui.edit} />
                                                            </button>
                                                            <button
                                                                type="button"
                                                                class="vp:btn vp:btn-ghost vp:btn-sm"
                                                                disabled={!!busy}
                                                                onclick={() => toggle(a)}
                                                            >
                                                                {a.enabled ? $L.l5319 : $L.l5320}
                                                            </button>
                                                            <button
                                                                type="button"
                                                                class="vp:btn vp:btn-ghost vp:btn-sm"
                                                                aria-label={$L.l045}
                                                                disabled={!!busy}
                                                                onclick={() => remove(a)}
                                                            >
                                                                <i class={$A.icons.ui.delete} />
                                                            </button>
                                                        </div>
                                                    )}
                                                </li>
                                            );
                                        })}
                                    </ol>
                                ),
                                attrs.canEdit && attrs.entities.length > 0 && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-sm vp:justify-self-start"
                                        data-new-automation
                                        onclick={() => edit(null)}
                                    >
                                        <i class={$A.icons.ui.plus} />
                                        {$L.l5295}
                                    </button>
                                ),
                            ]
                        )}
                    </div>
                </article>
            );
        },
    };
};
