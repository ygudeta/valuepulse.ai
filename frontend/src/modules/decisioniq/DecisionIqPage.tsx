import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { PageWrapper } from "@elements/PageWrapper";
import { DialogControls } from "@elements/DialogControls";
import { signedCurrency } from "@modules/bi/headlineValue";
import { ProductDecisions } from "@modules/products/ProductDecisions";
import { ShareScenario } from "@modules/decisioniq/ShareScenario";
import { RunCompare, properName, type RunRef } from "@modules/decisioniq/RunCompare";

/**
 * DecisionIQ home: every scenario as a list or a grid (like PulseBI boards, Databricks dashboards, Drive), with search,
 * filters and "New scenario". A scenario opens full width at /decisioniq/:product/:scenario; a new one starts at
 * /decisioniq/:product/new after picking a product with a certified ontology. /decisioniq/:product = the list for it.
 */
type DecisionProduct = {
    id: string;
    name: string;
    note?: string;
    hasOntology: boolean;
    certified: boolean;
    version?: number;
    entities: number;
    scenarios: number;
    lastRunAt?: string;
};
type ScenarioItem = {
    key: string;
    name: string;
    description?: string;
    productId: string;
    product: string;
    platform?: string;
    platformLabel?: string;
    template: string;
    templateName: string;
    templateIcon?: string;
    category?: string;
    problem?: string;
    engine: string;
    lastRun?: { at: string; status: string; baseline?: number; optimized?: number; unit?: string; label?: string; seconds?: number; by?: string };
    createdBy?: string;
    myAccess?: "view" | "run" | "owner";
    running?: { runKey: string; at: string; by?: string; phase: string; step: number; steps: number } | null;
    recentRuns?: Array<RunDot>;
    sharedWithMe?: boolean;
    sharedCount?: number;
    createdAt: string;
    updatedBy?: string;
    updatedAt: string;
};
type Scope = "all" | "mine" | "shared" | "ran" | "never";
type RunDot = { key: string; at: string; status: string; optimized?: number | null; unit?: string; by?: string };
type RunRow = {
    key: string;
    scenarioKey: string;
    scenario: string;
    productId: string;
    product: string;
    template: string;
    templateName: string;
    startedAt: string;
    finishedAt?: string | null;
    seconds?: number | null;
    by?: string;
    status: string;
    phase?: string;
    error?: string;
    engine?: string;
    solver?: string;
    solverUsed?: string;
    optimized?: number | null;
    baseline?: number | null;
    unit?: string;
    label?: string;
    published: number;
};
const statusKind = (st: string) =>
    st == "optimal" ? "ok" : st == "feasible" ? "warn" : st == "running" ? "running" : st == "interrupted" ? "off" : "fail";
const statusLabel = (st: string) =>
    st == "optimal" ? $L.l4258 : st == "feasible" ? $L.l4259 : st == "running" ? $L.l4256 : st == "interrupted" ? $L.l4260 : st == "infeasible" ? $L.l4261 : $L.l4262;
const runHref = (productId: string, scenario: string, run?: string) =>
    `${$V.routes.list.decisioniqscenario.replace(":id", productId).replace(":scenario", scenario)}${run ? `?run=${encodeURIComponent(run)}` : ""}`;
/** a run's status as an icon: check / warning / cross / spinner / dash */
const StatusIcon: m.Component<{ status: string; title?: string }> = {
    view: ({ attrs: { status, title } }) => {
        const k = statusKind(status);
        return (
            <i
                data-run-icon={k}
                title={title ?? statusLabel(status)}
                class={
                    k == "ok"
                        ? "vp:i-[hugeicons--checkmark-circle-02]"
                        : k == "warn"
                          ? "vp:i-[hugeicons--alert-circle]"
                          : k == "running"
                            ? $A.icons.ui.spinnerRing
                            : k == "off"
                              ? "vp:i-[hugeicons--minus-sign-circle]"
                              : "vp:i-[hugeicons--cancel-circle]"
                }
            />
        );
    },
};
/** the last five runs, oldest to newest, padded like Databricks' "Recent runs" */
const RecentRuns: m.Component<{ s: { productId: string; key: string; recentRuns?: Array<RunDot> } }> = {
    view: ({ attrs: { s } }) => {
        const runs = [...(s.recentRuns ?? [])].reverse();
        return (
            <span data-recent-runs onclick={(e: Event) => e.stopPropagation()}>
                {Array.from({ length: 5 - runs.length }).map(() => (
                    <i data-run-icon="none" />
                ))}
                {runs.map((r) => (
                    <a
                        href={runHref(s.productId, s.key, r.key)}
                        title={`${statusLabel(r.status)} · ${new Date(r.at).toLocaleString()}${r.by ? ` · ${r.by}` : ""}${r.optimized != null ? ` · ${money(r.optimized, r.unit)}` : ""}`}
                        onclick={(e: Event) => (e.preventDefault(), m.route.set(runHref(s.productId, s.key, r.key)))}
                    >
                        {m(StatusIcon, { status: r.status, title: "" })}
                    </a>
                ))}
            </span>
        );
    },
};

const PLATFORM_IMAGES: Record<string, string> = {
    databricks: "/images/platforms/databricks.png",
    snowflake: "/images/platforms/snowflake.png",
    bigquery: "/images/platforms/google_bigquery.png",
    mssql: "/images/platforms/mssql_db.png",
    sqlserver: "/images/platforms/mssql_db.png",
    oracledb: "/images/platforms/oracle_db.png",
    oracle: "/images/platforms/oracle_db.png",
    mysql: "/images/platforms/mysql_db.png",
    postgresql: "/images/platforms/pgsql_db.png",
};
const TEMPLATE_ICONS: Record<string, string> = {
    aircraft_recovery: "vp:i-[hugeicons--airplane-01]",
    crew_recovery: "vp:i-[hugeicons--user-group]",
    supply_network: "vp:i-[hugeicons--delivery-truck-01]",
    shift_scheduling: "vp:i-[hugeicons--calendar-03]",
};
const templateIcon = (t: string) => TEMPLATE_ICONS[t] ?? "vp:i-[hugeicons--chart-relationship]";

const remember = {
    get: (k: string) => {
        try {
            return localStorage.getItem("vp.decisioniq." + k);
        } catch {
            return null;
        }
    },
    set: (k: string, v: string) => {
        try {
            localStorage.setItem("vp.decisioniq." + k, v);
        } catch {}
    },
};

/** "$211.6K" for currency results, else compact numbers with the unit. */
export const money = (v?: number | null, unit?: string) => {
    if (v == null || Number.isNaN(v)) return "–";
    const compact = (n: number) => new Intl.NumberFormat("en-US", { notation: Math.abs(n) >= 10000 ? "compact" : "standard", maximumFractionDigits: 1 }).format(n);
    return unit == "$" ? signedCurrency(v, compact) : `${compact(v)}${unit ? " " + unit : ""}`;
};

/** Last outcome: optimized value and what it saves against the baseline plan. */
const Outcome: m.Component<{ s: ScenarioItem; big?: boolean }> = {
    view: ({ attrs: { s, big } }) => {
        const r = s.lastRun;
        if (s.running)
            return (
                <span data-outcome="running" title={s.running.phase}>
                    <i class={$A.icons.ui.spinnerRing} />
                    <strong>{$L.l4256}</strong>
                    <em>{s.running.phase}</em>
                </span>
            );
        if (!r) return <span data-outcome="never">{$L.l4010}</span>;
        if (r.status == "failed" || r.status == "error" || r.status == "data_error") return <span data-outcome="failed">{$L.l4011}</span>;
        if (r.optimized == null) return <span data-outcome="failed">{r.status == "failed" || r.status == "error" ? $L.l4011 : statusLabel(r.status)}</span>;
        const save = r.baseline != null && r.baseline !== 0 ? (r.baseline - r.optimized) / Math.abs(r.baseline) : null;
        return (
            <span data-outcome={r.status} data-big={big ? "" : undefined} title={r.label}>
                <strong>{money(r.optimized, r.unit)}</strong>
                {save != null && Math.abs(save) >= 0.0005 && (
                    <em data-good={save > 0 ? "true" : "false"}>
                        {save > 0 ? "▼" : "▲"} {Math.abs(save * 100).toFixed(1)}% {$L.l4012}
                    </em>
                )}
            </span>
        );
    },
};

const Source: m.Component<{ s: ScenarioItem }> = {
    view: ({ attrs: { s } }) => (
        <span data-source title={`${s.product}${s.platformLabel ? " · " + s.platformLabel : ""}`}>
            {s.platform && PLATFORM_IMAGES[s.platform] ? <img src={PLATFORM_IMAGES[s.platform]} alt="" /> : <i class={$A.icons.repository[360]} />}
            <span>
                <b>{s.product}</b>
                <small>{s.platformLabel ?? ""}</small>
            </span>
        </span>
    ),
};

const Owner: m.Component<{ name?: string }> = {
    view: ({ attrs: { name } }) => (
        <span data-owner title={name ?? ""}>
            <i>
                {(name ?? "?")
                    .split(/\s+/)
                    .map((w) => w[0])
                    .slice(0, 2)
                    .join("")}
            </i>
            <span>{(name ?? "").split(/\s+/)[0]}</span>
        </span>
    ),
};

/** New scenario: choose the data product whose certified ontology the scenario runs on. */
const NewScenario: m.ClosureComponent<VPTypeApp.DialogAttributes & { products: Array<DecisionProduct> }> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "large";
    let q = "",
        showUncertified = false;
    const pick = (p: DecisionProduct) => {
        $U.dialog.close(attrs);
        m.route.set($V.routes.list.decisioniqscenario, { id: p.id, scenario: "new" });
    };
    return {
        view: () => {
            const match = (p: DecisionProduct) => !q || p.name.toLowerCase().includes(q.toLowerCase());
            const certified = attrs.products.filter((p) => p.certified && match(p)),
                other = attrs.products.filter((p) => !p.certified && match(p));
            const card = (p: DecisionProduct) => (
                // a draft ontology is enough to set a scenario up (runs wait for certification); no ontology is not
                <button type="button" data-product-card disabled={!p.certified && !p.hasOntology} onclick={() => (p.certified || p.hasOntology) && pick(p)}>
                    <i class={$A.icons.repository[360]} />
                    <span>
                        <b>{p.name}</b>
                        <small data-ontology={p.certified ? "certified" : p.hasOntology ? "draft" : "none"}>
                            {p.certified ? $L.l3816.replace("%v%", String(p.version ?? "")) : p.hasOntology ? $L.l3817 : $L.l3818}
                            {p.entities > 0 && ` · ${p.entities} ${$L.l553}`}
                            {p.scenarios > 0 && ` · ${(p.scenarios == 1 ? $L.l3821 : $L.l3819).replace("%n%", String(p.scenarios))}`}
                        </small>
                    </span>
                    {(p.certified || p.hasOntology) && <i class="vp:i-[hugeicons--arrow-right-01]" />}
                </button>
            );
            return (
                <article class="DecisionNewScenario">
                    {/** no wrap: the long subtitle pushed the close button onto its own line under the title */}
                    <header class="vp:flex-nowrap!">
                        <div class="vp:min-w-0 vp:flex-1">
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l4009}</h3>
                            <p class="vp:text-xs vp:opacity-70">{$L.l4013}</p>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <label class="vp:input vp:input-sm vp:w-full">
                        <i class={$A.icons.ui.searchBold} />
                        <input type="search" placeholder={$L.l3814} value={q} oncreate={({ dom }) => (dom as HTMLInputElement).focus()} oninput={(e: Event) => (q = (e.target as HTMLInputElement).value)} />
                    </label>
                    <small data-heading>
                        {$L.l4014} <span>{certified.length}</span>
                    </small>
                    <div data-product-cards>
                        {certified.length ? (
                            certified.map(card)
                        ) : (
                            // no 360 product at all: say what to do first, not "nothing matches"
                            <p data-empty>{!attrs.products.length ? $L.l6156 : $L.l4015}</p>
                        )}
                    </div>
                    {other.length > 0 && (
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs vp:w-max" onclick={() => (showUncertified = !showUncertified)}>
                            <i class={showUncertified ? $A.icons.ui.chevronUp : $A.icons.ui.chevronDown} />
                            {$L.l4016.replace("%n%", String(other.length))}
                        </button>
                    )}
                    {showUncertified && <div data-product-cards data-muted>{other.map(card)}</div>}
                </article>
            );
        },
    };
};

export const DecisionIqPage: m.ClosureComponent = () => {
    let products: Array<DecisionProduct> | null = null,
        scenarios: Array<ScenarioItem> | null = null,
        error = "";
    const ui = {
        scope: "all" as Scope,
        search: "",
        template: "",
        product: "",
        view: (remember.get("view") == "grid" ? "grid" : "list") as "grid" | "list",
        tab: (m.route.param("tab") == "runs" ? "runs" : "scenarios") as "scenarios" | "runs",
        runStatus: "" as "" | "succeeded" | "failed" | "running",
        runMine: false,
        runSearch: "",
        runScenario: "",
        /** Runs › Compare: picking runs, and the runs being compared (?compare=product.run,product.run) */
        picking: false,
        picked: [] as Array<RunRef>,
        compare: (m.route.param("compare") ?? "")
            .split(",")
            .map((x: string) => x.split("."))
            .filter((x: Array<string>) => x.length == 2 && x[0] && x[1])
            .map(([productId, key]: Array<string>) => ({ productId, key })) as Array<RunRef>,
    };
    // ---------------- runs (all scenarios)
    let runRows: Array<RunRow> | null = null,
        runTimer: any = 0;
    const loadRuns = () => {
        const params: Record<string, string> = { limit: "300" };
        if (ui.runStatus) params.status = ui.runStatus;
        if (ui.runMine) params.mine = "true";
        if (ui.runScenario) params.scenario = ui.runScenario;
        $U.http
            .query<any>({ url: "/decisioniq/runs", method: "GET", params, background: true } as any)
            .then((r: any) => (runRows = (r?.data ?? r) as Array<RunRow>))
            .catch((e: any) => (error = e?.response?.message || $L.l104))
            .finally(m.redraw);
    };
    const setCompare = (refs: Array<RunRef>) => {
        ui.compare = refs;
        ui.picking = false;
        ui.picked = [];
        const params: Record<string, string> = { tab: "runs" };
        if (refs.length) params.compare = refs.map((r) => `${r.productId}.${r.key}`).join(",");
        m.route.set(m.route.get().split("?")[0], params, { replace: !refs.length });
    };
    const hasPlan = (r: RunRow) => r.status == "optimal" || r.status == "feasible";
    const isPicked = (r: RunRow) => ui.picked.some((x) => x.key == r.key);
    const togglePick = (r: RunRow) => {
        if (isPicked(r)) ui.picked = ui.picked.filter((x) => x.key != r.key);
        else if (ui.picked.length < 4) ui.picked.push({ productId: r.productId, key: r.key });
    };
    const setTab = (t: "scenarios" | "runs") => {
        ui.compare = [];
        ui.tab = t;
        if (t == "runs") loadRuns();
        m.route.set(m.route.get().split("?")[0], t == "runs" ? { tab: "runs" } : {}, { replace: true });
    };
    if (ui.tab == "runs") loadRuns();
    const duration = (sec?: number | null) =>
        sec == null ? "–" : sec < 60 ? `${sec.toFixed(sec < 10 ? 1 : 0)} s` : sec < 3600 ? `${Math.floor(sec / 60)} min ${Math.round(sec % 60)} s` : `${(sec / 3600).toFixed(1)} h`;
    const runsView = () => {
        if (ui.compare.length >= 2)
            return m(RunCompare, {
                refs: ui.compare,
                onBack: () => setCompare([]),
                onOpen: (r) => m.route.set(runHref(r.productId, r.scenarioKey, r.key)),
            });
        const q = ui.runSearch.trim().toLowerCase();
        const rows = (runRows ?? []).filter(
            (r) => !q || `${r.scenario} ${r.product} ${r.key} ${r.by ?? ""} ${r.solverUsed ?? ""} ${r.templateName}`.toLowerCase().includes(q),
        );
        // the list follows runs in progress
        clearTimeout(runTimer);
        if (rows.some((r) => r.status == "running")) runTimer = setTimeout(() => document.visibilityState == "visible" && loadRuns(), 5000);
        const status = (st: typeof ui.runStatus, label: string) => (
            <button type="button" role="tab" aria-selected={ui.runStatus == st ? "true" : "false"} onclick={() => ((ui.runStatus = st), loadRuns())}>
                {label}
            </button>
        );
        return [
            <div data-toolbar>
                <div role="tablist">
                    {status("", $L.l4018)}
                    {status("succeeded", $L.l4264)}
                    {status("failed", $L.l4265)}
                    {status("running", $L.l4256)}
                </div>
                <button type="button" data-chip aria-pressed={ui.runMine ? "true" : "false"} onclick={() => ((ui.runMine = !ui.runMine), loadRuns())}>
                    <i class="vp:i-[hugeicons--user]" />
                    {$L.l4266}
                </button>
                <select class="vp:select vp:select-sm vp:w-auto" value={ui.runScenario} onchange={(e: Event) => ((ui.runScenario = (e.target as HTMLSelectElement).value), loadRuns())}>
                    <option value="">{$L.l4267}</option>
                    {(scenarios ?? []).map((sc) => (
                        <option value={sc.key}>
                            {sc.name} · {sc.product}
                        </option>
                    ))}
                </select>
                <label class="vp:input vp:input-sm">
                    <i class={$A.icons.ui.searchBold} />
                    <input type="search" placeholder={$L.l4268} value={ui.runSearch} oninput={(e: Event) => (ui.runSearch = (e.target as HTMLInputElement).value)} />
                </label>
                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" title={$L.l4242} onclick={loadRuns}>
                    <i class="vp:i-[hugeicons--refresh]" />
                </button>
                {/* compare: pick 2–4 finished runs, then open them side by side */}
                {ui.picking ? (
                    <span data-compare-pick>
                        <small>{$L.l5719}</small>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-compare-go disabled={ui.picked.length < 2} onclick={() => setCompare(ui.picked)}>
                            <i class="vp:i-[hugeicons--git-compare]" />
                            {$L.l5718.replace("%n%", String(ui.picked.length))}
                        </button>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => ((ui.picking = false), (ui.picked = []))}>
                            {$L.l5720}
                        </button>
                    </span>
                ) : (
                    <button type="button" class="vp:btn vp:btn-sm" data-compare-start onclick={() => (ui.picking = true)}>
                        <i class="vp:i-[hugeicons--git-compare]" />
                        {$L.l5699}
                    </button>
                )}
            </div>,
            !runRows ? (
                <div data-skeleton>
                    {[1, 2, 3, 4].map(() => (
                        <p class="vp:h-12 vp:skeleton vp:rounded-box" />
                    ))}
                </div>
            ) : rows.length == 0 ? (
                <p data-none>{$L.l4269}</p>
            ) : (
                <div data-run-list role="table">
                    <div data-row-head role="row">
                        <span />
                        <span>{$L.l4270}</span>
                        <span>{$L.l064}</span>
                        <span>{$L.l4025}</span>
                        <span>{$L.l4271}</span>
                        <span>{$L.l4272}</span>
                        <span>{$L.l4273}</span>
                        <span>{$L.l4274}</span>
                    </div>
                    {rows.map((r) => (
                        <a
                            data-row
                            role="row"
                            data-picked={ui.picking && isPicked(r) ? "true" : undefined}
                            href={runHref(r.productId, r.scenarioKey, r.key)}
                            onclick={(e: Event) => {
                                e.preventDefault();
                                // while picking, a click selects finished runs instead of opening them
                                if (ui.picking) {
                                    // say why a run can't be picked instead of silently ignoring the click
                                    // only runs with a plan compare: "error", "data_error", "infeasible" are failed runs too
                                    if (r.status == "running" || !hasPlan(r))
                                        return void $U.toast.open({ type: "info", message: r.status == "running" ? $L.l6159 : $L.l6158 });
                                    return void togglePick(r);
                                }
                                m.route.set(runHref(r.productId, r.scenarioKey, r.key));
                            }}
                        >
                            <span title={ui.picking && r.status == "running" ? $L.l6159 : ui.picking && !hasPlan(r) ? $L.l6158 : undefined}>
                                {ui.picking && hasPlan(r) ? (
                                    <input type="checkbox" class="vp:checkbox vp:checkbox-sm vp:checkbox-primary" checked={isPicked(r)} disabled={!isPicked(r) && ui.picked.length >= 4} tabindex={-1} />
                                ) : (
                                    m(StatusIcon, { status: r.status })
                                )}
                            </span>
                            <span data-when title={new Date(r.startedAt).toLocaleString()}>
                                <b>{new Date(r.startedAt).toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" })}</b>
                                <small>{$U.date.humanized(r.startedAt)}</small>
                            </span>
                            <span data-cell-name>
                                <span data-template-icon>
                                    <i class={templateIcon(r.template)} />
                                </span>
                                <span>
                                    <b title={r.scenario}>{r.scenario}</b>
                                    <small>
                                        {r.product} · <code>{r.key.slice(0, 8)}</code>
                                    </small>
                                </span>
                            </span>
                            <span>
                                {r.status == "running" ? (
                                    <span data-outcome="running">
                                        <strong>{$L.l4256}</strong>
                                        <em>{r.phase}</em>
                                    </span>
                                ) : r.optimized != null ? (
                                    <span data-outcome={r.status}>
                                        <strong>{money(r.optimized, r.unit)}</strong>
                                        {r.baseline != null && r.baseline !== 0 && Math.abs((r.baseline - r.optimized) / r.baseline) >= 0.0005 && (
                                            <em data-good={r.baseline > r.optimized ? "true" : "false"}>
                                                {r.baseline > r.optimized ? "▼" : "▲"} {Math.abs(((r.baseline - r.optimized) / r.baseline) * 100).toFixed(1)}% {$L.l4012}
                                            </em>
                                        )}
                                    </span>
                                ) : (
                                    <span data-outcome="failed" title={r.error}>
                                        {statusLabel(r.status)}
                                    </span>
                                )}
                            </span>
                            <span data-solver>
                                {properName(r.solverUsed ?? r.solver)}
                                {r.solver == "compare" && <small>{$L.l4275}</small>}
                            </span>
                            <span data-engine>{properName(r.engine)}</span>
                            <span data-duration>{duration(r.seconds)}</span>
                            <span data-by>
                                {m(Owner, { name: r.by })}
                                {r.published > 0 && (
                                    <i data-published title={$L.l4276.replace("%n%", String(r.published))} class="vp:i-[hugeicons--upload-square-02]" />
                                )}
                            </span>
                        </a>
                    ))}
                </div>
            ),
        ];
    };
    const states: Record<string, VPTypeApp.ArchetypeState<any>> = {};
    const stateFor = (id: string) => (states[id] ??= $U.http.document({ path: $V.api.endpoints.products.decisions, params: { id } }));
    const load = () => {
        $U.http
            .query<any>({ url: $V.api.endpoints.decisioniq.products, method: "GET", background: true })
            .then((r: any) => (products = (r?.data ?? r) as Array<DecisionProduct>))
            .catch((e: any) => (error = e?.response?.message || $L.l104))
            .finally(m.redraw);
        $U.http
            .query<any>({ url: $V.api.endpoints.decisioniq.scenarios, method: "GET", background: true })
            .then((r: any) => (scenarios = (r?.data ?? r) as Array<ScenarioItem>))
            .catch((e: any) => (error = e?.response?.message || $L.l104))
            .finally(m.redraw);
    };
    load();
    const me = () => String(($V.user.me as any)?.name ?? "");
    const inScope = (s: ScenarioItem, sc: Scope) =>
        sc == "mine" ? !!s.createdBy && s.createdBy == me() : sc == "shared" ? !!s.sharedWithMe : sc == "ran" ? !!s.lastRun : sc == "never" ? !s.lastRun : true;
    const openScenario = (s: ScenarioItem) => m.route.set($V.routes.list.decisioniqscenario, { id: s.productId, scenario: s.key });
    // opened for one product (Open in DecisionIQ): start on that product; otherwise choose one
    const newScenario = (productId?: string) =>
        productId
            ? m.route.set($V.routes.list.decisioniqscenario, { id: productId, scenario: "new" })
            : products && $U.dialog.open(NewScenario, { products });
    /** the scenario whose delete is being confirmed in place (no browser confirm()) */
    let confirmDelete = "";
    const remove = (s: ScenarioItem) => {
        confirmDelete = "";
        $U.http
            .query({ url: $V.api.endpoints.products.decisionScenario, method: "DELETE", params: { id: s.productId, key: s.key }, background: true })
            .then(() => (scenarios = (scenarios ?? []).filter((x) => x !== s)))
            .catch((e: any) => $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 }))
            .finally(m.redraw);
    };
    const menu = (s: ScenarioItem) => (
        <span
            data-row-menu
            // while a delete is being confirmed the menu stays visible (it is hover-only otherwise)
            class={confirmDelete == `${s.productId}/${s.key}` ? "vp:relative vp:opacity-100!" : undefined}
            onclick={(e: Event) => (e.preventDefault(), e.stopPropagation())}
        >
            <button
                type="button"
                class="vp:btn vp:btn-ghost vp:btn-xs vp:btn-square"
                title={$L.l4159}
                onclick={() =>
                    $U.dialog.open(ShareScenario, { productId: s.productId, scenarioKey: s.key, name: s.name, onShared: (n: number) => ((s.sharedCount = n), m.redraw()) })
                }
            >
                <i class="vp:i-[solar--share-linear]" />
            </button>
            {(s.myAccess ?? "owner") == "owner" &&
                (confirmDelete == `${s.productId}/${s.key}` ? (
                    <span
                        data-confirm-delete
                        class="vp:absolute vp:top-1/2 vp:right-0 vp:z-10 vp:flex vp:-translate-y-1/2 vp:items-center vp:gap-1 vp:whitespace-nowrap vp:rounded-box vp:bg-base-100 vp:p-2 vp:text-xs vp:shadow-md"
                        role="alert"
                    >
                        <span>{$L.l3760}</span>
                        <button type="button" class="vp:btn vp:btn-error vp:btn-xs" onclick={() => remove(s)}>
                            {$L.l045}
                        </button>
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" onclick={() => (confirmDelete = "")}>
                            {$L.l080}
                        </button>
                    </span>
                ) : (
                    <button
                        type="button"
                        class="vp:btn vp:btn-ghost vp:btn-xs vp:btn-square"
                        title={$L.l045}
                        aria-label={$L.l045}
                        onclick={() => (confirmDelete = `${s.productId}/${s.key}`)}
                    >
                        <i class={$A.icons.ui.delete} />
                    </button>
                ))}
        </span>
    );
    /** shared with me / view only / shared with N people, next to the owner */
    const shareBadge = (s: ScenarioItem) =>
        s.sharedWithMe ? (
            <span data-share-badge data-kind={s.myAccess} title={s.myAccess == "view" ? $L.l4174 : $L.l4175}>
                <i class="vp:i-[solar--users-group-rounded-linear]" />
                {s.myAccess == "view" ? $L.l4161 : $L.l4160}
            </span>
        ) : s.sharedCount ? (
            <span data-share-badge title={$L.l4176.replace("%n%", String(s.sharedCount))}>
                <i class="vp:i-[solar--share-linear]" />
                {s.sharedCount}
            </span>
        ) : null;

    const home = (productFilter?: string) => {
        const all = scenarios ?? [];
        const q = ui.search.trim().toLowerCase();
        const product = productFilter || ui.product;
        const list = all
            .filter((s) => inScope(s, ui.scope))
            .filter((s) => !ui.template || s.template == ui.template)
            .filter((s) => !product || s.productId == product)
            .filter((s) => !q || `${s.name} ${s.description ?? ""} ${s.product} ${s.templateName}`.toLowerCase().includes(q));
        const facet = <K extends keyof ScenarioItem>(key: K, label: (s: ScenarioItem) => string) => {
            const n = new Map<string, { label: string; count: number }>();
            all.forEach((s) => {
                const v = String(s[key]);
                n.set(v, { label: label(s), count: (n.get(v)?.count ?? 0) + 1 });
            });
            return [...n.entries()].sort((a, b) => b[1].count - a[1].count);
        };
        const templates = facet("template", (s) => s.templateName),
            productsF = facet("productId", (s) => s.product);
        const productName = product ? (products?.find((p) => p.id == product)?.name ?? all.find((s) => s.productId == product)?.product) : "";
        return (
            <section class="vp:sh-container-lg DecisionIqHome" data-scroll-content>
                <div class="vp:sh-page-header">
                    <b data-pageheader-title>
                        <i class="vp:i-[hugeicons--chart-relationship]" />
                        {$L.l3723}
                        {scenarios && <small data-count>{all.length}</small>}
                    </b>
                    <div data-pageheader-tools>
                        <button class="vp:btn vp:btn-primary" disabled={!products && !productFilter} onclick={() => newScenario(productFilter)}>
                            <i class={$A.icons.ui.plus} />
                            {$L.l4009}
                        </button>
                    </div>
                </div>
                <p data-intro>{$L.l4017}</p>
                {/* opened for one product: say which, even before it has scenarios */}
                {productFilter && !(scenarios && all.length > 0) && (
                    <div data-facets data-product-context>
                        <button type="button" data-chip aria-pressed="true" title={$L.l4018} onclick={() => m.route.set($V.routes.list.decisioniq)}>
                            <i class={$A.icons.repository[360]} />
                            {productName || productFilter}
                            <i class={$A.icons.ui.cancelX} />
                        </button>
                    </div>
                )}
                {error && <div class="vp:alert vp:alert-error vp:text-sm">{error}</div>}
                <div data-main-tabs class="vp:join">
                    <button type="button" class="vp:join-item vp:btn vp:btn-sm" aria-pressed={ui.tab == "scenarios" ? "true" : "false"} onclick={() => setTab("scenarios")}>
                        <i class="vp:i-[hugeicons--chart-relationship]" /> {$L.l4277}
                    </button>
                    <button type="button" class="vp:join-item vp:btn vp:btn-sm" aria-pressed={ui.tab == "runs" ? "true" : "false"} onclick={() => setTab("runs")}>
                        <i class="vp:i-[hugeicons--task-done-01]" /> {$L.l4278}
                    </button>
                </div>
                {ui.tab == "runs" ? runsView() : null}
                {ui.tab == "scenarios" && scenarios && all.length > 0 && (
                    <div data-toolbar>
                        <div role="tablist">
                            {(["all", "mine", "shared", "ran", "never"] as Array<Scope>).map((sc) => (
                                <button type="button" role="tab" aria-selected={ui.scope == sc ? "true" : "false"} onclick={() => (ui.scope = sc)}>
                                    {{ all: $L.l4018, mine: $L.l1273, shared: $L.l4173, ran: $L.l4019, never: $L.l4010 }[sc]}
                                    <small>{all.filter((s) => inScope(s, sc)).length}</small>
                                </button>
                            ))}
                        </div>
                        <label class="vp:input vp:input-sm">
                            <i class={$A.icons.ui.searchBold} />
                            <input type="search" placeholder={$L.l4020} value={ui.search} oninput={(e: Event) => (ui.search = (e.target as HTMLInputElement).value)} />
                        </label>
                        <div data-view-toggle class="vp:join">
                            {(["list", "grid"] as const).map((v) => (
                                <button
                                    type="button"
                                    class="vp:join-item vp:btn vp:btn-sm"
                                    aria-pressed={ui.view == v ? "true" : "false"}
                                    title={v == "grid" ? $L.l1284 : $L.l1285}
                                    onclick={() => {
                                        ui.view = v;
                                        remember.set("view", v);
                                    }}
                                >
                                    <i class={v == "grid" ? "vp:i-[tabler--layout-grid]" : "vp:i-[tabler--list]"} />
                                    <span data-view-label>{v == "grid" ? $L.l4029 : $L.l4030}</span>
                                </button>
                            ))}
                        </div>
                    </div>
                )}
                {ui.tab == "scenarios" && scenarios && all.length > 0 && (templates.length > 1 || productsF.length > 1 || product) && (
                    <div data-facets>
                        {templates.length > 1 &&
                            templates.map(([v, f]) => (
                                <button type="button" data-chip aria-pressed={ui.template == v ? "true" : "false"} onclick={() => (ui.template = ui.template == v ? "" : v)}>
                                    <i class={templateIcon(v)} />
                                    {f.label}
                                    <small>{f.count}</small>
                                </button>
                            ))}
                        {productFilter ? (
                            <button type="button" data-chip aria-pressed="true" onclick={() => m.route.set($V.routes.list.decisioniq)}>
                                <i class={$A.icons.repository[360]} />
                                {productName}
                                <i class={$A.icons.ui.cancelX} />
                            </button>
                        ) : (
                            productsF.length > 1 && (
                                <select class="vp:select vp:select-sm vp:w-auto" data-product-filter value={ui.product} onchange={(e: Event) => (ui.product = (e.target as HTMLSelectElement).value)}>
                                    <option value="">{$L.l4028}</option>
                                    {productsF.map(([v, f]) => (
                                        <option value={v}>
                                            {f.label} ({f.count})
                                        </option>
                                    ))}
                                </select>
                            )
                        )}
                    </div>
                )}
                {ui.tab == "runs" ? null : !scenarios && !error ? (
                    <div data-skeleton>
                        {[1, 2, 3, 4].map(() => (
                            <p class="vp:h-12 vp:skeleton vp:rounded-box" />
                        ))}
                    </div>
                ) : all.length == 0 ? (
                    <div data-empty-state>
                        <i class="vp:i-[hugeicons--chart-relationship]" />
                        <b>{$L.l4021}</b>
                        {/** no 360 product in the org yet: the first step is publishing one, not a scenario */}
                        <p>{products && !products.length && !productFilter ? $L.l6156 : $L.l4022}</p>
                        {products && !products.length && !productFilter ? (
                            <button class="vp:btn vp:btn-primary vp:btn-sm" onclick={() => m.route.set($V.routes.list.products)}>
                                <i class="vp:i-[hugeicons--arrow-right-01]" />
                                {$L.l6157}
                            </button>
                        ) : (
                            <button class="vp:btn vp:btn-primary vp:btn-sm" disabled={!products && !productFilter} onclick={() => newScenario(productFilter)}>
                                <i class={$A.icons.ui.plus} />
                                {$L.l4009}
                            </button>
                        )}
                    </div>
                ) : list.length == 0 ? (
                    <p data-none>{$L.l4023}</p>
                ) : ui.view == "list" ? (
                    <div data-scenario-list role="table">
                        <div data-row-head role="row">
                            <span>{$L.l064}</span>
                            <span>{$L.l4024}</span>
                            <span>{$L.l4025}</span>
                            <span>{$L.l4263}</span>
                            <span>{$L.l4026}</span>
                            <span>{$L.l501}</span>
                            <span>{$L.l4027}</span>
                            <span />
                        </div>
                        {list.map((s) => (
                            <a data-row role="row" href={`${$V.routes.list.decisioniqscenario.replace(":id", s.productId).replace(":scenario", s.key)}`} onclick={(e: Event) => (e.preventDefault(), openScenario(s))}>
                                <span data-cell-name>
                                    <span data-template-icon><i class={templateIcon(s.template)} /></span>
                                    <span>
                                        <b>{s.name}</b>
                                        <small>
                                            {s.templateName}
                                            {s.problem && ` · ${s.problem}`}
                                        </small>
                                    </span>
                                </span>
                                <span>{m(Source, { s })}</span>
                                <span>{m(Outcome, { s })}</span>
                                <span>{m(RecentRuns, { s })}</span>
                                <span data-engine>{properName(s.engine)}</span>
                                <span data-owner-cell>
                                    {m(Owner, { name: s.createdBy })}
                                    {shareBadge(s)}
                                </span>
                                <span data-when title={new Date(s.updatedAt).toLocaleString()}>
                                    {$U.date.humanized(s.lastRun?.at && s.lastRun.at > s.updatedAt ? s.lastRun.at : s.updatedAt)}
                                </span>
                                {menu(s)}
                            </a>
                        ))}
                    </div>
                ) : (
                    <div data-scenario-cards>
                        {list.map((s) => (
                            <a data-card href={`${$V.routes.list.decisioniqscenario.replace(":id", s.productId).replace(":scenario", s.key)}`} onclick={(e: Event) => (e.preventDefault(), openScenario(s))}>
                                <header>
                                    <span data-template-icon><i class={templateIcon(s.template)} /></span>
                                    <b title={s.name}>{s.name}</b>
                                    {menu(s)}
                                </header>
                                <div data-card-body>
                                    <small>
                                        {s.templateName}
                                        {s.problem && ` · ${s.problem}`}
                                    </small>
                                    {m(Outcome, { s, big: true })}
                                    {m(Source, { s })}
                                    <small data-engine>
                                        <i class="vp:i-[hugeicons--cpu]" /> {properName(s.engine)}
                                    </small>
                                </div>
                                <footer>
                                    {m(Owner, { name: s.createdBy })}
                                    {shareBadge(s)}
                                    {m(RecentRuns, { s })}
                                    <span data-when>{$U.date.humanized(s.lastRun?.at && s.lastRun.at > s.updatedAt ? s.lastRun.at : s.updatedAt)}</span>
                                </footer>
                            </a>
                        ))}
                    </div>
                )}
            </section>
        );
    };

    // runs started elsewhere (another tab, a colleague, PulseIQ, the API) appear when the page is looked at again
    const refreshOnReturn = () => document.visibilityState == "visible" && load();
    // while a scenario is running, the list follows it
    const listPoll = setInterval(() => scenarios?.some((x) => x.running) && document.visibilityState == "visible" && load(), 5000);

    return {
        oncreate: () => {
            document.addEventListener("visibilitychange", refreshOnReturn);
            window.addEventListener("focus", refreshOnReturn);
        },
        onremove: () => {
            clearInterval(listPoll);
            document.removeEventListener("visibilitychange", refreshOnReturn);
            window.removeEventListener("focus", refreshOnReturn);
        },
        view: () => {
            const id = m.route.param("id"),
                scenario = m.route.param("scenario");
            if (id && scenario) {
                const name = products?.find((p) => p.id == id)?.name ?? scenarios?.find((s) => s.productId == id)?.product ?? "";
                return m(
                    PageWrapper,
                    { className: "DecisionIqPage" },
                    <section class="DecisionIqScenario">
                        {m(ProductDecisions, {
                            key: `${id}/${scenario}`,
                            entity: { id, kit: "360", name } as unknown as VPTypeProducts.CompoundLight,
                            state: stateFor(id),
                            title: name,
                            focus: true,
                            scenario,
                            onNavigate: (to) => {
                                if (to.back) {
                                    load();
                                    m.route.set($V.routes.list.decisioniq);
                                } else if (to.scenario) m.route.set($V.routes.list.decisioniqscenario, { id, scenario: to.scenario }, { replace: true });
                            },
                        })}
                    </section>,
                );
            }
            return m(PageWrapper, { className: "DecisionIqPage" }, home(id));
        },
    };
};
