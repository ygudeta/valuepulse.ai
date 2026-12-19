import m from "mithril";
import { OntologyRules } from "@modules/products/OntologyRules";
import type { OntologyReviewContext } from "@modules/products/OntologyReview";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ChartBoard } from "@elements/ChartBoard";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { PublishPlan } from "@elements/SaveToSource";
import { ShareScenario } from "@modules/decisioniq/ShareScenario";
import { RunModel, type ModelInfo } from "@modules/decisioniq/RunModel";
import { RunExplain } from "@modules/decisioniq/RunExplain";
import { SolverSettings } from "@modules/decisioniq/SolverSettings";

/**
 * DecisionIQ: optimisation scenarios (LP/MIP solved with HiGHS) on the product's certified ontology.
 * A scenario binds each dataset of a template to an ontology entity and each field to a column of that entity's table,
 * so every number in a result traces back to a table and column. Runs need a certified ontology (enforced server-side).
 */

type Column = { name: string; type?: string; property?: string; description?: string };
type Entity = {
    key: string;
    name: string;
    type?: string;
    color?: string;
    tableId?: string;
    table?: string;
    platform?: string;
    connection?: string;
    reviewed: boolean;
    columns: Array<Column>;
};
type FieldSpec = { name: string; label: string; type: string; required: boolean; description?: string };
type DatasetSpec = { name: string; label: string; description: string; required: boolean; fields: Array<FieldSpec> };
type ParamSpec = {
    name: string;
    label: string;
    type: string;
    default: any;
    unit?: string;
    description?: string;
    min?: number;
    max?: number;
    source?: string;
    group: string;
};
type ObjectiveSpec = { name: string; label: string; sense: "min" | "max"; unit?: string; description?: string };
type Spec = {
    id: string;
    name: string;
    category: string;
    problem: string;
    description: string;
    icon?: string;
    datasets: Array<DatasetSpec>;
    params: Array<ParamSpec>;
    objectives: Array<ObjectiveSpec>;
};
type ObjectiveCfg = {
    mode: "weighted" | "single" | "priority";
    kpi?: string;
    steps?: Array<{ kpi: string; tolerance: number }>;
    targets?: Array<{ kpi: string; op: "<=" | ">="; value: number | null }>;
};
type ObjectiveReport = {
    mode: string;
    steps: Array<{
        kpi: string;
        label: string;
        unit?: string;
        sense: string;
        value: number | null;
        tolerance: number;
        tieBreak: boolean;
        status: string;
        note?: string;
    }>;
    targets: Array<{
        kpi: string;
        label: string;
        unit?: string;
        op: string;
        value: number;
        achieved: number | null;
        met: boolean | null;
    }>;
};
/** Which rows a scenario uses (one day, one carrier...): applied at the source on every engine. */
type RowFilter = { column: string; op: string; values: Array<string> };
type Binding = {
    dataset: string;
    entityKey?: string;
    entityName?: string;
    tableId?: string;
    table?: string;
    fields: Record<string, string>;
    filters?: Array<RowFilter>;
};
const FILTER_OPS: Array<[string, string]> = [
    ["=", "="],
    ["!=", "≠"],
    ["in", "is one of"],
    ["not_in", "is not one of"],
    [">", ">"],
    [">=", "≥"],
    ["<", "<"],
    ["<=", "≤"],
    ["between", "between"],
];
type Options = { timeLimit: number; gapRel: number; engine: string; solver: string };
type RunSummary = {
    runKey: string;
    at: string;
    by?: string;
    status: string;
    baseline?: number;
    optimized?: number;
    unit?: string;
    label?: string;
    seconds?: number;
};
type RunningInfo = {
    runKey: string;
    at: string;
    by?: string;
    phase: string;
    solver?: string;
    step: number;
    steps: number;
};
/** One part of a plain-words request and what became of it (kept with the scenario). */
type ReviewItem = {
    id: string;
    group: "included" | "assumed" | "not_included";
    kind: string;
    part: string;
    landed?: string;
    note?: string;
};
type Proposal = {
    question?: {
        kind: "objective" | "dataset";
        dataset?: string;
        text: string;
        options: Array<{ value: string; label: string }>;
    } | null;
    runnable: boolean;
    template?: string;
    templateName?: string;
    templateReason?: string;
    name?: string;
    request: string;
    bindings: Array<Binding>;
    objective?: ObjectiveCfg | null;
    review: Array<ReviewItem>;
    included: number;
    assumed: number;
    notIncluded: number;
};
type Scenario = {
    _key: string;
    review?: Array<ReviewItem>;
    request?: string;
    templateReason?: string;
    running?: RunningInfo | null;
    name: string;
    description?: string;
    createdBy?: string;
    template: string;
    bindings: Array<Binding>;
    params: Record<string, any>;
    options: Options;
    objective?: ObjectiveCfg | null;
    updatedAt: string;
    updatedBy?: string;
    lastRun?: RunSummary;
};
type CatalogItem = { id: string; label: string; description: string; available: boolean };
type Workspace = {
    /** someone else can certify products: adding columns makes me the version's author, so (four-eyes) not me */
    othersCanCertify?: boolean;
    /** may use "Describe it in words": can create scenarios and manage the data product */
    canDescribe?: boolean;
    ontology?: {
        version: number;
        certified: boolean;
        certifiedBy?: string;
        certifiedAt?: string;
        certifiedVersion?: number;
        entities: Array<Entity>;
    };
    templates: Array<{
        spec: Spec;
        suggested: Array<Binding>;
        requiredDatasets: number;
        boundRequiredDatasets: number;
        fit: number;
    }>;
    scenarios: Array<Scenario>;
    engines: Array<CatalogItem>;
    /** Why no composable engine is offered (operational source: compute pushdown only) */
    engineNote?: string | null;
    solvers: Array<CatalogItem>;
    service?: string;
};
type Step = {
    kind: string;
    label: string;
    detail?: string;
    status: string;
    ms?: number;
    rows?: number;
    sql?: string;
    platform?: string;
    connection?: string;
    table?: string;
    entity?: string;
    columns?: Array<{ field: string; column: string; property?: string }>;
};
type Kpi = {
    key: string;
    label: string;
    baseline?: number;
    optimized?: number;
    unit?: string;
    better: "lower" | "higher" | "neutral";
    format: string;
};
type Table = {
    key: string;
    title: string;
    note?: string;
    columns: Array<{ key: string; label: string; type: string }>;
    rows: Array<Record<string, any>>;
};
type Run = {
    _key: string;
    solver?: string;
    engine?: string;
    published?: Array<{ table: string; target: string; connection: string; rows: number; at: string; by?: string }>;
    /** set on runs made by an explain job */
    explainJob?: string;
    explainBase?: string;
    explainKind?: string;
    variant?: string;
    scenarioName: string;
    startedAt: string;
    finishedAt: string;
    by?: string;
    status: string;
    error?: string;
    ontology: { version: number; certifiedBy?: string; certifiedAt?: string };
    steps: Array<Step>;
    result?: {
        status: string;
        kpis?: Array<Kpi>;
        tables?: Array<Table>;
        charts?: Array<any>;
        insights?: Array<string>;
        warnings?: Array<string>;
        params?: Array<{ name: string; label: string; value: any; unit?: string; source: string; group: string }>;
        dataChecks?: Array<{ label: string; check: string; status: string; detail: string }>;
        objective?: { baseline: number; optimized: number; unit: string; label: string };
        objectiveReport?: ObjectiveReport;
        context?: Record<string, any>;
        model?: ModelInfo;
        stats?: { comparison?: Array<any>; [k: string]: any };
    };
};
type RunItem = {
    key: string;
    startedAt: string;
    by?: string;
    status: string;
    baseline?: number;
    optimized?: number;
    unit?: string;
};

interface ProductDecisions {
    entity: VPTypeProducts.CompoundLight;
    state: VPTypeApp.ArchetypeState<Workspace>;
    /** Heading shown above the workspace (the DecisionIQ page passes the product name). */
    title?: string;
    /** DecisionIQ page: one scenario (or the template gallery) full width, no scenario sidebar. */
    focus?: boolean;
    /** Scenario to open, or "new" for the template gallery. */
    scenario?: string;
    /** Focus mode: the page routes when a scenario is created, deleted, or the user goes back. */
    onNavigate?: (to: { scenario?: string; back?: boolean }) => void;
}

const ep = () => $V.api.endpoints.products;

const fmt = {
    num: (v: any, digits = 0) =>
        v === null || v === undefined || Number.isNaN(+v)
            ? "–"
            : (+v).toLocaleString(undefined, { maximumFractionDigits: digits, minimumFractionDigits: 0 }),
    money: (v: any) =>
        v === null || v === undefined
            ? "–"
            : (+v).toLocaleString(undefined, { style: "currency", currency: "USD", maximumFractionDigits: 0 }),
    value: (v: any, format?: string, unit?: string) =>
        format == "currency" || unit == "$"
            ? fmt.money(v)
            : format == "percent"
              ? `${fmt.num(v, 1)}%`
              : `${fmt.num(v, Math.abs(+v) < 10 ? 1 : 0)}${unit && unit != "$" ? " " + unit : ""}`,
    time: (iso?: string) =>
        iso
            ? new Date(iso.endsWith("Z") || iso.includes("+") ? iso : iso).toLocaleString(undefined, {
                  month: "short",
                  day: "numeric",
                  hour: "2-digit",
                  minute: "2-digit",
              })
            : "–",
    cell: (v: any, type: string) => {
        if (v === null || v === undefined || v === "") return "–";
        if (type == "currency") return fmt.money(v);
        if (type == "datetime")
            return new Date(v).toLocaleString(undefined, {
                month: "short",
                day: "numeric",
                hour: "2-digit",
                minute: "2-digit",
                hour12: false,
            });
        if (type == "date") return String(v).slice(0, 10);
        if (type == "number" || type == "integer") return fmt.num(v, type == "number" ? 2 : 0);
        return String(v);
    },
};

const platformLabel = (p?: string) =>
    ({
        mssql: "SQL Server",
        sqlserver: "SQL Server",
        oracledb: "Oracle",
        mysql: "MySQL",
        postgresql: "PostgreSQL",
        snowflake: "Snowflake",
        bigquery: "BigQuery",
        databricks: "Databricks",
    })[(p || "").toLowerCase()] ?? p;

/** A run status in words: the raw "error" / "data_error" keys used to show up lowercase in badges and the timeline. */
const runStatusLabel = (st?: string) =>
    st == "optimal"
        ? $L.l3785
        : st == "feasible"
          ? $L.l3786
          : st == "failed" || st == "error"
            ? $L.l3787
            : st == "data_error"
              ? $L.l6452
              : st == "infeasible"
                ? $L.l6451
                : st == "interrupted"
                  ? $L.l6453
                  : st == "running"
                    ? $L.l4256
                    : // any other solver status ("time_limit"): words with a capital, never the raw lowercase key
                      (st ?? "").replace(/_/g, " ").replace(/^./, (c) => c.toUpperCase());

const api = <T,>(url: string, method: "GET" | "POST" | "PUT" | "DELETE", params: Record<string, any>, body?: object) =>
    $U.http.query<T>({ url, method, params, body, background: true }).then((r: any) => r as T);

export const ProductDecisions: m.ClosureComponent<ProductDecisions> = ({ attrs }) => {
    const { entity, state } = attrs,
        productId = entity.id;
    let selected: string | null = null,
        creating = false,
        draft: Scenario | null = null,
        dirty = false,
        busy: "" | "save" | "run" | "delete" | "create" | "describe" = "",
        /** "Describe it in words": the request, and what the proposer sent back (a question, or a draft kept in `draft`) */
        describeText = "",
        proposal: Proposal | null = null,
        /** an in-place confirm (no browser confirm()): deleting the scenario, or adding columns to the ontology */
        confirming: "" | "delete" | "promote" = "",
        runs: Array<RunItem> = [],
        run: Run | null = null,
        view: "setup" | "results" = "setup",
        tableTab = "",
        showSql: Record<number, boolean> = {};
    if (attrs.scenario == "new") creating = true;
    let opened = false;
    const openRequested = () => {
        if (opened || !attrs.scenario || attrs.scenario == "new" || !state.touched) return;
        opened = true;
        open(attrs.scenario);
    };
    // background: a 403 (a shared scenario whose product I can't open) is explained on the page below, not by the
    // generic "no permission" toast, and the rejection is handled (it surfaced as an uncaught page error)
    state.touched
        ? setTimeout(openRequested)
        : state
              .get({ options: { background: true } })
              .then(() => openRequested())
              .catch(() => m.redraw());

    const ws = () => state.data as Workspace | null,
        spec = (id?: string) => ws()?.templates.find((t) => t.spec.id == id)?.spec,
        entityOf = (key?: string) => ws()?.ontology?.entities.find((e) => e.key == key);

    let whatIf: { label: string; changes: string } | null = null;
    /** the ?run= the page was opened with: a different one later (another Recent runs icon) loads that run */
    let routedRun: string | null = null;
    /** the run in progress on the open scenario (this page's, a colleague's, PulseIQ's…), polled until it ends */
    let running: RunningInfo | null = null,
        pollTimer: any = 0,
        tick: any = 0;
    const stopPolling = () => {
        clearInterval(pollTimer);
        clearInterval(tick);
        pollTimer = tick = 0;
    };
    const watchRun = () => {
        if (pollTimer) return;
        tick = setInterval(m.redraw, 1000); // elapsed time
        pollTimer = setInterval(() => {
            const key = draft?._key;
            if (!key) return stopPolling();
            api<{ scenario: Scenario; runs: Array<RunItem> }>(ep().decisionScenario, "GET", { id: productId, key })
                .then((d) => {
                    if (draft?._key != key) return;
                    if (d.scenario.running) {
                        running = d.scenario.running;
                        return;
                    }
                    // finished: show it (when this page didn't start it, its own request shows it)
                    const was = running?.runKey;
                    running = null;
                    stopPolling();
                    runs = d.runs ?? runs;
                    draft.lastRun = d.scenario.lastRun;
                    if (was && busy != "run" && d.runs?.[0]?.key == was) loadRun(was);
                })
                .catch(() => undefined)
                .finally(m.redraw);
        }, 3000);
    };
    const elapsed = (from: string) => {
        const s = Math.max(0, Math.round((Date.now() - new Date(from).getTime()) / 1000));
        return s < 60 ? `${s} s` : `${Math.floor(s / 60)} min ${String(s % 60).padStart(2, "0")} s`;
    };
    /** the caller's access to the open scenario (view | run | owner); sharedCount = people it is shared with */
    let access: "view" | "run" | "owner" = "owner",
        sharedCount = 0;
    const canRun = () => access != "view";
    const open = (key: string) => {
        selected = key;
        creating = false;
        run = null;
        view = "setup";
        dirty = false;
        const s = ws()?.scenarios.find((x) => x._key == key);
        draft = s ? $U.object.clone(s) : null;
        access = "owner";
        api<{ scenario: Scenario; runs: Array<RunItem>; myAccess?: "view" | "run" | "owner"; sharedCount?: number }>(
            ep().decisionScenario,
            "GET",
            { id: productId, key },
        )
            .then((d) => {
                access = d.myAccess ?? "owner";
                sharedCount = d.sharedCount ?? 0;
                draft = d.scenario;
                stopPolling();
                running = d.scenario.running ?? null;
                if (running) watchRun();
                runs = d.runs ?? [];
                // a what-if proposed by PulseIQ (?whatif={"lever": value}): filled in, unsaved, for a person to review and run
                const wi = m.route.param("whatif");
                whatIf = null;
                if (wi && draft)
                    try {
                        const changes = JSON.parse(wi) as Record<string, number>;
                        Object.assign((draft.params ??= {}), changes);
                        dirty = true;
                        whatIf = {
                            label: m.route.param("whatifLabel") || $L.l4145,
                            changes: Object.entries(changes)
                                .map(([k, v]) => `${k} = ${v}`)
                                .join(", "),
                        };
                    } catch {
                        whatIf = null;
                    }
                // a link to one run (?run=…, from the Runs list or Recent runs) opens that run; otherwise the last one
                const wanted = m.route.param("run");
                routedRun = wanted ?? null;
                // without a link: the latest run with a plan, so a failed last try doesn't hide the last good result
                // (the failed one stays one click away in the run list)
                const first =
                    wanted && (d.runs ?? []).some((x) => x.key == wanted)
                        ? wanted
                        : ((d.runs ?? []).find((x) => x.status == "optimal" || x.status == "feasible")?.key ??
                          d.scenario.lastRun?.runKey);
                if (first) loadRun(first, true).then(() => whatIf && ((view = "setup"), m.redraw()));
            })
            .catch(() => undefined)
            .finally(m.redraw);
    };

    const loadRun = (runKey: string, quiet = false) =>
        api<Run>(ep().decisionRun, "GET", { id: productId, run: runKey })
            .then((r) => {
                run = r;
                tableTab = r.result?.tables?.[0]?.key ?? "";
                quiet || (view = "results");
                if (quiet && r) view = "results";
            })
            .catch(() => undefined)
            .finally(m.redraw);

    const create = (tpl: Workspace["templates"][number]) => {
        busy = "create";
        api<Scenario>(
            ep().decisionScenarios,
            "POST",
            { id: productId },
            { template: tpl.spec.id, name: tpl.spec.name, bindings: tpl.suggested, params: {} },
        )
            .then((s) => {
                ws()?.scenarios.unshift(s);
                if (attrs.focus && attrs.onNavigate) attrs.onNavigate({ scenario: s._key });
                else open(s._key);
            })
            .catch((e) => $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 }))
            .finally(() => {
                busy = "";
                m.redraw();
            });
    };

    /** Ask for a proposal. A question comes back at most once; an answer is sent with the same words. Nothing is saved or run. */
    const propose = (answer?: { kind: string; dataset?: string; value: string }) => {
        const text = describeText.trim();
        if (!text || busy) return;
        busy = "describe";
        api<Proposal>(ep().decisionDescribe, "POST", { id: productId }, { text, answer })
            .then((p) => {
                proposal = p;
                if (p.question || !p.runnable) return;
                // a draft in the existing editor: not saved, not run
                creating = false;
                selected = null;
                run = null;
                runs = [];
                running = null;
                view = "setup";
                access = "owner";
                sharedCount = 0;
                draft = {
                    _key: "",
                    name: p.name ?? p.templateName ?? "",
                    template: p.template!,
                    bindings: p.bindings,
                    params: {},
                    options: { timeLimit: 30, gapRel: 0.01, engine: "source-arrow-duckdb", solver: "compare" },
                    objective: p.objective ?? null,
                    review: p.review,
                    request: p.request,
                    templateReason: p.templateReason,
                    updatedAt: new Date().toISOString(),
                };
                dirty = true;
            })
            .catch((e) => $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 }))
            .finally(() => {
                busy = "";
                m.redraw();
            });
    };

    const save = () => {
        if (!draft) return Promise.resolve(null);
        busy = "save";
        const isNew = !draft._key;
        return api<Scenario>(
            isNew ? ep().decisionScenarios : ep().decisionScenario,
            isNew ? "POST" : "PUT",
            isNew ? { id: productId } : { id: productId, key: draft._key },
            {
                template: isNew ? draft.template : undefined,
                review: draft.review,
                request: draft.request,
                templateReason: draft.templateReason,
                name: draft.name,
                description: draft.description,
                bindings: draft.bindings,
                params: draft.params,
                options: draft.options,
                objective: draft.objective
                    ? {
                          ...draft.objective,
                          targets: (draft.objective.targets ?? []).filter(
                              (t) => t.kpi && t.value !== null && t.value !== undefined && !Number.isNaN(t.value),
                          ),
                      }
                    : { mode: "weighted" },
            },
        )
            .then((s) => {
                const list = ws()?.scenarios ?? [],
                    i = list.findIndex((x) => x._key == s._key);
                i >= 0 ? (list[i] = s) : list.unshift(s);
                draft = { ...s, lastRun: draft?.lastRun };
                dirty = false;
                if (isNew) {
                    // a scenario that was only a proposal is now saved (still not run)
                    selected = s._key;
                    proposal = null;
                    describeText = "";
                    if (attrs.focus && attrs.onNavigate) attrs.onNavigate({ scenario: s._key });
                }
                return s;
            })
            .catch((e) => {
                $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 });
                return Promise.reject(e);
            })
            .finally(() => {
                busy = "";
                m.redraw();
            });
    };

    let fillTargets = false; // after a "measure" run: fill empty targets from what the run measured
    const execute = (measure = false) => {
        if (!draft) return;
        const key = draft._key,
            pending = measure ? (draft.objective?.targets ?? []).map((t) => ({ ...t })) : null; // save drops targets without a value
        (dirty ? save() : Promise.resolve(null))
            .then(() => {
                busy = "run";
                running = {
                    runKey: "",
                    at: new Date().toISOString(),
                    by: $L.l4254,
                    phase: $L.l4255,
                    step: 0,
                    steps: 4,
                };
                watchRun();
                m.redraw();
                return api<Run>(ep().decisionRunScenario, "POST", { id: productId, key });
            })
            .then((r) => {
                run = r;
                newer = null;
                running = null;
                stopPolling();
                if (pending && draft?.objective) {
                    draft.objective.targets = pending;
                    fillTargets = true;
                } else view = "results";
                tableTab = r.result?.tables?.[0]?.key ?? "";
                runs.unshift({
                    key: r._key,
                    startedAt: r.startedAt,
                    by: r.by,
                    status: r.status,
                    baseline: r.result?.objective?.baseline,
                    optimized: r.result?.objective?.optimized,
                    unit: r.result?.objective?.unit,
                });
                const s = ws()?.scenarios.find((x) => x._key == key);
                s &&
                    (s.lastRun = {
                        runKey: r._key,
                        at: r.startedAt,
                        by: r.by,
                        status: r.status,
                        baseline: r.result?.objective?.baseline,
                        optimized: r.result?.objective?.optimized,
                        unit: r.result?.objective?.unit,
                    });
                r.status == "failed" && $U.toast.open({ type: "error", message: r.error || $L.l104 });
            })
            .catch((e) => e && $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 }))
            .finally(() => {
                busy = "";
                m.redraw();
            });
    };

    /** Columns the scenario binds that are not ontology properties yet. */
    const unpromoted = () =>
        (draft?.bindings ?? []).flatMap((b) => {
            const e = entityOf(b.entityKey);
            return Object.values(b.fields).filter((col) => e?.columns.some((c) => c.name == col && !c.property));
        });

    const promote = () => {
        confirming = "";
        if (!draft) return;
        const key = draft._key;
        (dirty ? save() : Promise.resolve(null))
            .then(() => {
                busy = "save";
                m.redraw();
                return api<{ added: Array<string>; version: number }>(ep().decisionPromote, "POST", {
                    id: productId,
                    key,
                });
            })
            .then((r) => {
                $U.toast.open({ type: "success", message: $L.l3808.replace("%n%", String(r.added.length)) });
                return state.get({ options: { background: true } });
            })
            .catch((e) => e && $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 }))
            .finally(() => {
                busy = "";
                m.redraw();
            });
    };

    const remove = () => {
        confirming = "";
        if (!draft) return;
        busy = "delete";
        const key = draft._key;
        api(ep().decisionScenario, "DELETE", { id: productId, key })
            .then(() => {
                const list = ws()?.scenarios ?? [];
                list.splice(
                    list.findIndex((x) => x._key == key),
                    1,
                );
                selected = null;
                draft = null;
                run = null;
                if (attrs.focus) attrs.onNavigate?.({ back: true });
            })
            .catch((e) => $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 }))
            .finally(() => {
                busy = "";
                m.redraw();
            });
    };

    // ------------------------------------------------------------------ views

    /** Decision rules drawer (the ontology's rules), opened from the certification bar. */
    const openRules = () => {
        let graph: VPTypeProducts.OntologyEntitiesGraph | undefined;
        const fetchGraph = () =>
            $U.http
                .query<any>({
                    url: $V.api.endpoints.products.ontology,
                    method: "GET",
                    params: { id: productId },
                    background: true,
                })
                .then((r: any) => (graph = r?.data ?? r));
        const ctx: OntologyReviewContext = {
            get data() {
                return graph as any;
            },
            productId: () => productId,
            assets: () => [],
            canEdit: () => $U.auth.can($A.permissions.productUpdate, $A.scopes.products, entity),
            canCertify: () => $U.auth.can($A.permissions.productCertify, $A.scopes.products, entity),
            editing: null,
            apply: (g) => {
                graph = g;
                state.get(); // certification may have changed
                m.redraw();
            },
            reload: () => fetchGraph().then(() => m.redraw()),
        };
        fetchGraph()
            .then(() => $U.dialog.open(OntologyRules, { ctx }))
            .catch((e: any) => $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 }));
    };

    const certificationBar = (w: Workspace) => {
        const o = w.ontology;
        if (!o) return <div class="vp:alert vp:text-sm vp:alert-warning">{$L.l3724}</div>;
        return o.certified ? (
            <div data-certification="certified">
                <i class="vp:i-[hugeicons--checkmark-badge-01]" />
                <span>
                    {$L.l3725
                        .replace("%v%", String(o.certifiedVersion ?? o.version))
                        .replace("%by%", o.certifiedBy || "")
                        .replace("%date%", fmt.time(o.certifiedAt))}
                </span>
            </div>
        ) : (
            <div data-certification="draft">
                <i class="vp:i-[hugeicons--alert-02]" />
                <span>{$L.l3726}</span>
            </div>
        );
    };

    const sidebar = (w: Workspace) => (
        <aside>
            <button
                type="button"
                class={`vp:btn vp:w-full vp:btn-sm ${creating ? "vp:btn-primary" : ""}`}
                onclick={() => {
                    creating = true;
                    selected = null;
                    draft = null;
                    run = null;
                }}
            >
                <i class="vp:i-[hugeicons--add-01]" />
                {$L.l3727}
            </button>
            <small data-heading>{$L.l3728}</small>
            {w.scenarios.length == 0 && <small data-empty>{$L.l3729}</small>}
            <ul>
                {w.scenarios.map((s) => {
                    const t = spec(s.template),
                        r = s.lastRun;
                    return (
                        <li>
                            <button
                                type="button"
                                aria-current={String(selected == s._key)}
                                onclick={() => open(s._key)}
                            >
                                <b>{s.name}</b>
                                <small>{t?.name ?? s.template}</small>
                                {r && r.optimized !== undefined && r.optimized !== null && (
                                    <small data-run={r.status}>
                                        {fmt.value(r.optimized, undefined, r.unit)} · {fmt.time(r.at)}
                                    </small>
                                )}
                            </button>
                        </li>
                    );
                })}
            </ul>
        </aside>
    );

    /** The review list: every part of the request in exactly one of Included, Assumed, Not included. */
    const reviewList = (items: Array<ReviewItem>, request?: string, reason?: string) => {
        const groups: Array<[ReviewItem["group"], string]> = [
            ["included", $L.l14261],
            ["assumed", $L.l14262],
            ["not_included", $L.l14263],
        ];
        return (
            <section data-request-review>
                <header>
                    <h4>{$L.l14260}</h4>
                    <small>{$L.l14264}</small>
                    {request && (
                        <blockquote data-request-text aria-label={$L.l14267}>
                            {request}
                        </blockquote>
                    )}
                    {reason && <p data-template-reason>{reason}</p>}
                </header>
                <div data-review-groups>
                    {groups.map(([g, label]) => {
                        const list = items.filter((x) => x.group == g);
                        return (
                            <div data-review-group={g}>
                                <h5>
                                    {label} <span data-review-count>{list.length}</span>
                                </h5>
                                {list.length == 0 ? (
                                    <small data-empty>–</small>
                                ) : (
                                    <ul>
                                        {list.map((x) => (
                                            <li data-review-item={x.id} data-kind={x.kind}>
                                                <b>{x.part}</b>
                                                {x.landed && <small data-landed>{x.landed}</small>}
                                                {x.note && <small data-note>{x.note}</small>}
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </div>
                        );
                    })}
                </div>
            </section>
        );
    };

    const describeBox = (w: Workspace) => {
        const allowed = w.canDescribe !== false;
        const q = proposal?.question;
        return (
            <section data-describe>
                <h4>
                    <i class="vp:i-[hugeicons--ai-magic]" /> {$L.l14255}
                </h4>
                <p>{$L.l14256}</p>
                <textarea
                    class="vp:textarea vp:w-full"
                    rows={3}
                    maxlength={1000}
                    aria-label={$L.l14255}
                    disabled={!allowed || busy == "describe"}
                    value={describeText}
                    oninput={(ev: Event) => {
                        describeText = (ev.target as HTMLTextAreaElement).value;
                        proposal = null;
                    }}
                />
                {!allowed && <small data-describe-denied>{$L.l14259}</small>}
                {q && (
                    <div data-describe-question role="group" aria-label={$L.l14266}>
                        <b>{$L.l14266}</b>
                        <p>{q.text}</p>
                        <div>
                            {q.options.map((o) => (
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-sm"
                                    disabled={!!busy}
                                    onclick={() => propose({ kind: q.kind, dataset: q.dataset, value: o.value })}
                                >
                                    {o.label}
                                </button>
                            ))}
                        </div>
                    </div>
                )}
                {proposal && !proposal.question && !proposal.runnable && (
                    <div data-describe-nofit>
                        <b>{proposal.templateReason}</b>
                        <small>{$L.l14268}</small>
                        {reviewList(proposal.review, proposal.request)}
                    </div>
                )}
                <div data-describe-actions>
                    <button
                        type="button"
                        class="vp:btn vp:btn-primary vp:btn-sm"
                        disabled={!allowed || !describeText.trim() || !!busy}
                        onclick={() => propose()}
                    >
                        {busy == "describe" ? (
                            <i class={$A.icons.ui.spinnerRing} />
                        ) : (
                            <i class="vp:i-[hugeicons--ai-magic]" />
                        )}
                        {$L.l14257}
                    </button>
                    <small>{$L.l14258}</small>
                </div>
            </section>
        );
    };

    const gallery = (w: Workspace) => (
        <section data-gallery>
            <header>
                <h3>{$L.l3730}</h3>
                <p>{$L.l3731}</p>
            </header>
            {describeBox(w)}
            <div data-cards>
                {w.templates.map((t) => (
                    <article data-fit={t.fit >= 1 ? "full" : t.fit > 0 ? "partial" : "none"}>
                        <div>
                            <span class="vp:badge vp:badge-ghost vp:badge-sm">{t.spec.category}</span>
                            <span
                                class="vp:badge vp:badge-outline vp:badge-sm"
                                title={t.spec.problem == "LP" ? $L.l3732 : $L.l3733}
                            >
                                {t.spec.problem}
                            </span>
                        </div>
                        <h4>{t.spec.name}</h4>
                        <p>{t.spec.description}</p>
                        <small data-fit-label>
                            <i
                                class={
                                    t.fit >= 1
                                        ? "vp:i-[hugeicons--checkmark-circle-02]"
                                        : "vp:i-[hugeicons--information-circle]"
                                }
                            />
                            {$L.l3734
                                .replace("%n%", String(t.boundRequiredDatasets))
                                .replace("%of%", String(t.requiredDatasets))}
                        </small>
                        <button
                            type="button"
                            class={`vp:btn vp:btn-sm ${t.fit >= 1 ? "vp:btn-primary" : ""}`}
                            disabled={!!busy}
                            onclick={() => create(t)}
                        >
                            {busy == "create" ? (
                                <i class={$A.icons.ui.spinnerRing} />
                            ) : (
                                <i class="vp:i-[hugeicons--add-01]" />
                            )}
                            {$L.l3735}
                        </button>
                    </article>
                ))}
            </div>
        </section>
    );

    const columnOption = (c: Column) => (
        <option value={c.name}>
            {c.property ? `${c.property} · ${c.name}` : c.name}
            {c.type ? ` (${c.type})` : ""}
        </option>
    );

    /** "Which rows": filters on the dataset's table (values for in/not_in are comma-separated; between takes two). */
    const filtersEditor = (b: Binding, e: Entity) => {
        const list = b.filters ?? [];
        const set = (next: Array<RowFilter>) => {
            b.filters = next.length ? next : undefined;
            dirty = true;
        };
        return (
            <div data-row-filters>
                <div data-row-filters-head>
                    <i class="vp:i-[hugeicons--filter]" />
                    <b>{$L.l5282}</b>
                    <small>{list.length ? $L.l5283 : $L.l5284}</small>
                </div>
                {list.map((f, i) => (
                    <div data-row-filter>
                        <select
                            class="vp:select vp:select-xs"
                            aria-label={$L.l3742}
                            value={f.column}
                            onchange={(ev: Event) => (
                                (f.column = (ev.target as HTMLSelectElement).value),
                                (dirty = true)
                            )}
                        >
                            {e.columns.map((c) => (
                                <option value={c.name}>{c.property ? `${c.property} (${c.name})` : c.name}</option>
                            ))}
                        </select>
                        <select
                            class="vp:select vp:select-xs"
                            aria-label={$L.l5285}
                            value={f.op}
                            onchange={(ev: Event) => {
                                f.op = (ev.target as HTMLSelectElement).value;
                                if (f.op == "between") f.values = [f.values[0] ?? "", f.values[1] ?? ""];
                                else if (f.op != "in" && f.op != "not_in") f.values = f.values.slice(0, 1);
                                dirty = true;
                            }}
                        >
                            {FILTER_OPS.map(([v, label]) => (
                                <option value={v}>{label}</option>
                            ))}
                        </select>
                        {f.op == "between" ? (
                            [0, 1].map((k) => (
                                <input
                                    class="vp:input vp:input-xs"
                                    aria-label={k ? $L.l5287 : $L.l5286}
                                    placeholder={k ? $L.l5287 : $L.l5286}
                                    value={f.values[k] ?? ""}
                                    oninput={(ev: Event) => (
                                        (f.values[k] = (ev.target as HTMLInputElement).value),
                                        (dirty = true)
                                    )}
                                />
                            ))
                        ) : (
                            <input
                                class="vp:input vp:input-xs"
                                aria-label={$L.l5288}
                                placeholder={f.op == "in" || f.op == "not_in" ? $L.l5289 : $L.l5288}
                                value={f.values.join(f.op == "in" || f.op == "not_in" ? ", " : "")}
                                oninput={(ev: Event) => {
                                    const v = (ev.target as HTMLInputElement).value;
                                    f.values =
                                        f.op == "in" || f.op == "not_in"
                                            ? v
                                                  .split(",")
                                                  .map((x) => x.trim())
                                                  .filter(Boolean)
                                            : [v];
                                    dirty = true;
                                }}
                            />
                        )}
                        <button
                            type="button"
                            class="vp:btn vp:btn-square vp:btn-ghost vp:btn-xs"
                            aria-label={$L.l045}
                            onclick={() => set(list.filter((_, j) => j != i))}
                        >
                            <i class={$A.icons.ui.delete} />
                        </button>
                    </div>
                ))}
                <button
                    type="button"
                    class="vp:btn vp:btn-ghost vp:btn-xs"
                    data-add-filter
                    onclick={() => set([...list, { column: e.columns[0]?.name ?? "", op: "=", values: [""] }])}
                >
                    <i class="vp:i-[hugeicons--add-01]" />
                    {$L.l5290}
                </button>
            </div>
        );
    };

    const bindingCard = (w: Workspace, d: DatasetSpec) => {
        const b = draft!.bindings.find((x) => x.dataset == d.name),
            e = entityOf(b?.entityKey),
            props = e?.columns.filter((c) => c.property) ?? [],
            others = e?.columns.filter((c) => !c.property) ?? [];
        const setEntity = (key: string) => {
            const ent = entityOf(key);
            const nb: Binding = {
                dataset: d.name,
                entityKey: ent?.key,
                entityName: ent?.name,
                tableId: ent?.tableId,
                table: ent?.table,
                fields: {},
            };
            // filters stay when the new entity has the column
            const keep = (b?.filters ?? []).filter((f) => ent?.columns.some((c) => c.name == f.column));
            if (keep.length) nb.filters = keep;
            // keep a field when the new entity has a column with the same name
            for (const f of d.fields) {
                const prev = b?.fields[f.name];
                if (prev && ent?.columns.some((c) => c.name == prev)) nb.fields[f.name] = prev;
            }
            draft!.bindings = [...draft!.bindings.filter((x) => x.dataset != d.name), ...(key ? [nb] : [])];
            dirty = true;
        };
        const missing = d.fields.filter((f) => f.required && !b?.fields[f.name]).length;
        return (
            <article data-binding data-complete={String(!!e && missing == 0)}>
                <header>
                    <div>
                        <h5>
                            {d.label}
                            {!d.required && <small>{$L.l3736}</small>}
                        </h5>
                        <p>{d.description}</p>
                    </div>
                    <label>
                        <span>{$L.l3737}</span>
                        <select
                            class="vp:select vp:select-sm"
                            value={b?.entityKey ?? ""}
                            onchange={(ev: Event) => setEntity((ev.target as HTMLSelectElement).value)}
                        >
                            <option value="">{d.required ? $L.l3738 : $L.l3739}</option>
                            {w.ontology?.entities
                                .filter((x) => x.tableId)
                                .map((x) => (
                                    <option value={x.key}>
                                        {x.name}
                                        {x.table ? ` — ${x.table}` : ""}
                                    </option>
                                ))}
                        </select>
                    </label>
                </header>
                {e && (
                    <div data-source>
                        <i class="vp:i-[hugeicons--database-01]" />
                        <span>
                            <b>{e.table}</b> · {platformLabel(e.platform)}
                            {e.connection ? ` · ${e.connection}` : ""}
                        </span>
                        {!e.reviewed && <span class="vp:badge vp:badge-xs vp:badge-warning">{$L.l3740}</span>}
                    </div>
                )}
                {e && (
                    <table>
                        <thead>
                            <tr>
                                <th>{$L.l3741}</th>
                                <th>{$L.l3742}</th>
                                <th>{$L.l3743}</th>
                            </tr>
                        </thead>
                        <tbody>
                            {d.fields.map((f) => {
                                const col = b?.fields[f.name] ?? "",
                                    c = e.columns.find((x) => x.name == col);
                                return (
                                    <tr data-missing={String(f.required && !col)}>
                                        <td>
                                            <b>{f.label}</b>
                                            <small>
                                                {f.type}
                                                {f.required ? "" : ` · ${$L.l3736}`}
                                            </small>
                                        </td>
                                        <td>
                                            <select
                                                class={`vp:select vp:w-full vp:select-xs ${f.required && !col ? "vp:select-warning" : ""}`}
                                                value={col}
                                                onchange={(ev: Event) => {
                                                    const v = (ev.target as HTMLSelectElement).value;
                                                    v ? (b!.fields[f.name] = v) : delete b!.fields[f.name];
                                                    dirty = true;
                                                }}
                                            >
                                                <option value="">{f.required ? $L.l3744 : $L.l3745}</option>
                                                {props.length > 0 && (
                                                    <optgroup label={$L.l3746}>{props.map(columnOption)}</optgroup>
                                                )}
                                                {others.length > 0 && (
                                                    <optgroup label={$L.l3747}>{others.map(columnOption)}</optgroup>
                                                )}
                                            </select>
                                        </td>
                                        <td>
                                            {c ? (
                                                <span data-lineage title={c.description || ""}>
                                                    <code>
                                                        {(e.table || "").split(".").pop()}.{c.name}
                                                    </code>
                                                    {c.property ? (
                                                        <span data-kind="property">
                                                            <i class="vp:i-[hugeicons--checkmark-badge-01]" />
                                                            {c.property}
                                                        </span>
                                                    ) : (
                                                        <span data-kind="column" title={$L.l3749}>
                                                            {$L.l3748}
                                                        </span>
                                                    )}
                                                </span>
                                            ) : (
                                                <small class="vp:opacity-50">–</small>
                                            )}
                                        </td>
                                    </tr>
                                );
                            })}
                        </tbody>
                    </table>
                )}
                {e && b && filtersEditor(b, e)}
            </article>
        );
    };

    const paramSourceText = (p: ParamSpec) => {
        if (!p.source) return null;
        const [ds, field] = p.source.split("."),
            b = draft!.bindings.find((x) => x.dataset == ds),
            col = b?.fields[field];
        return col && b?.table ? `${(b.table || "").split(".").pop()}.${col}` : null;
    };

    const paramsSection = (s: Spec) => {
        const groups: Array<[string, string]> = [
            ["costs", $L.l3750],
            ["levers", $L.l3751],
        ];
        return groups.map(([g, title]) => {
            const ps = s.params.filter((p) => (p.group || "costs") == g);
            if (!ps.length) return null;
            return (
                <section data-params>
                    <h4>{title}</h4>
                    <div>
                        {ps.map((p) => {
                            const fromData = paramSourceText(p),
                                v = draft!.params[p.name],
                                overridden = v !== undefined && v !== null && v !== "";
                            return (
                                <label title={p.description || ""}>
                                    <span>
                                        {p.label}
                                        {p.unit ? <small> ({p.unit})</small> : null}
                                    </span>
                                    <div class="vp:join vp:w-full">
                                        <input
                                            class="vp:join-item vp:input vp:w-full vp:input-sm"
                                            type={p.type == "date" ? "date" : "number"}
                                            step="any"
                                            min={p.min ?? undefined}
                                            max={p.max ?? undefined}
                                            placeholder={
                                                fromData
                                                    ? $L.l3752
                                                    : p.default === null || p.default === undefined
                                                      ? $L.l3753
                                                      : String(p.default)
                                            }
                                            value={overridden ? v : ""}
                                            oninput={(ev: Event) => {
                                                const raw = (ev.target as HTMLInputElement).value;
                                                raw === ""
                                                    ? delete draft!.params[p.name]
                                                    : (draft!.params[p.name] = p.type == "date" ? raw : +raw);
                                                dirty = true;
                                            }}
                                        />
                                        {overridden && (
                                            <button
                                                type="button"
                                                class="vp:join-item vp:btn vp:btn-sm"
                                                title={$L.l3754}
                                                onclick={() => {
                                                    delete draft!.params[p.name];
                                                    dirty = true;
                                                }}
                                            >
                                                <i class="vp:i-[hugeicons--cancel-01]" />
                                            </button>
                                        )}
                                    </div>
                                    <small data-param-source>
                                        {overridden
                                            ? $L.l3755
                                            : fromData
                                              ? $L.l3756.replace("%col%", fromData)
                                              : p.default === null || p.default === undefined
                                                ? $L.l3757
                                                : $L.l3758}
                                    </small>
                                </label>
                            );
                        })}
                    </div>
                </section>
            );
        });
    };

    const objectiveSection = (s: Spec) => {
        const objs = s.objectives ?? [];
        if (!objs.length) return null;
        const cfg: ObjectiveCfg = (draft!.objective ??= { mode: "weighted" }),
            byName = (k?: string) => objs.find((o) => o.name == k),
            dir = (o?: ObjectiveSpec) => (o?.sense == "max" ? $L.l3826 : $L.l3827),
            touch = () => (dirty = true),
            // what the last run measured for an objective: the baseline and the optimized plan (KPI keys can differ, e.g. coverage vs coverage_pct)
            measured = (name?: string) => {
                const o = byName(name),
                    ks = run?.result?.kpis ?? [];
                return o
                    ? (ks.find((k) => k.key == o.name) ??
                          ks.find((k) => k.label == o.label) ??
                          ks.find((k) => o.name.startsWith(k.key + "_")))
                    : undefined;
            },
            // a round number near the last plan's value, on the side that keeps that plan feasible
            nice = (v: number, op: string) => {
                const a = Math.abs(v),
                    step = a >= 10000 ? 1000 : a >= 1000 ? 100 : a >= 100 ? 10 : a >= 10 ? 1 : 0.1;
                return +((op == "<=" ? Math.ceil(v / step) : Math.floor(v / step)) * step).toFixed(2);
            },
            suggest = (t: { kpi: string; op: string; value: number | null }) => {
                const k = measured(t.kpi),
                    v = k?.optimized ?? k?.baseline;
                return v === null || v === undefined ? null : nice(v, t.op);
            },
            fmtT = (v: number | null | undefined, unit?: string) =>
                v === null || v === undefined
                    ? "–"
                    : fmt.value(
                          v,
                          unit == "%" ? "percent" : unit == "$" ? "currency" : "number",
                          unit == "%" || unit == "$" ? undefined : unit,
                      ),
            kpiSelect = (value: string | undefined, onchange: (v: string) => void, exclude: Array<string> = []) => (
                <select
                    class="vp:select vp:select-sm"
                    value={value ?? ""}
                    onchange={(e: Event) => (onchange((e.target as HTMLSelectElement).value), touch())}
                >
                    <option value="" disabled>
                        {$L.l3828}
                    </option>
                    {objs
                        .filter((o) => o.name == value || !exclude.includes(o.name))
                        .map((o) => (
                            <option value={o.name}>
                                {o.label}
                                {o.unit ? ` (${o.unit})` : ""}
                            </option>
                        ))}
                </select>
            ),
            modes: Array<[ObjectiveCfg["mode"], string, string]> = [
                ["weighted", $L.l3823.replace("%kpi%", objs[0].label.toLowerCase()), $L.l3824],
                ["single", $L.l3825, $L.l3829],
                ["priority", $L.l3830, $L.l3831],
            ];
        if (fillTargets && run?.result) {
            fillTargets = false;
            (cfg.targets ?? []).forEach((t) => (t.value === null || t.value === undefined) && (t.value = suggest(t)));
            dirty = true;
        }
        return (
            <section data-params data-objective>
                <h4>{$L.l3822}</h4>
                <div data-modes role="radiogroup">
                    {modes.map(([mode, label, help]) => (
                        <label data-mode aria-checked={String(cfg.mode == mode)}>
                            <input
                                type="radio"
                                class="vp:radio vp:radio-sm vp:radio-primary"
                                name="objective-mode"
                                checked={cfg.mode == mode}
                                onchange={() => {
                                    cfg.mode = mode;
                                    if (mode == "single" && !cfg.kpi) cfg.kpi = objs[1]?.name ?? objs[0].name;
                                    if (mode == "priority" && !cfg.steps?.length)
                                        cfg.steps = [{ kpi: objs[1]?.name ?? objs[0].name, tolerance: 0 }];
                                    touch();
                                }}
                            />
                            <span>
                                <b>{label}</b>
                                <small>{help}</small>
                            </span>
                        </label>
                    ))}
                </div>
                {cfg.mode == "single" && (
                    <div data-objective-row>
                        <span>{dir(byName(cfg.kpi))}</span>
                        {kpiSelect(cfg.kpi, (v) => (cfg.kpi = v))}
                        <small>{byName(cfg.kpi)?.description}</small>
                    </div>
                )}
                {cfg.mode == "priority" && (
                    <ol data-steps>
                        {(cfg.steps ?? []).map((st, i, all) => (
                            <li>
                                <b>{i + 1}.</b>
                                <span>{dir(byName(st.kpi))}</span>
                                {kpiSelect(
                                    st.kpi,
                                    (v) => (st.kpi = v),
                                    all.map((x) => x.kpi),
                                )}
                                {i < all.length - 1 && (
                                    <label title={$L.l3833}>
                                        <span>{$L.l3832}</span>
                                        <input
                                            class="vp:input vp:w-20 vp:input-sm"
                                            type="number"
                                            min="0"
                                            max="100"
                                            step="1"
                                            value={st.tolerance}
                                            oninput={(e: Event) => (
                                                (st.tolerance = +(e.target as HTMLInputElement).value || 0),
                                                touch()
                                            )}
                                        />
                                        <span>%</span>
                                    </label>
                                )}
                                <span data-step-actions>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-ghost vp:btn-xs"
                                        disabled={i == 0}
                                        title={$L.l3834}
                                        onclick={() => (all.splice(i - 1, 0, all.splice(i, 1)[0]), touch())}
                                    >
                                        <i class="vp:i-[hugeicons--arrow-up-01]" />
                                    </button>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-ghost vp:btn-xs"
                                        disabled={all.length == 1}
                                        title={$L.l3835}
                                        onclick={() => (all.splice(i, 1), touch())}
                                    >
                                        <i class="vp:i-[hugeicons--cancel-01]" />
                                    </button>
                                </span>
                            </li>
                        ))}
                        {(cfg.steps ?? []).length < objs.length && (
                            <li>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-xs"
                                    onclick={() => {
                                        const used = (cfg.steps ?? []).map((x) => x.kpi),
                                            next = objs.find((o) => !used.includes(o.name));
                                        next && (cfg.steps ??= []).push({ kpi: next.name, tolerance: 0 });
                                        touch();
                                    }}
                                >
                                    <i class="vp:i-[hugeicons--add-01]" />
                                    {$L.l3836}
                                </button>
                            </li>
                        )}
                    </ol>
                )}
                {cfg.mode != "weighted" && (
                    <small data-param-source>{$L.l3837.replace("%kpi%", objs[0].label.toLowerCase())}</small>
                )}
                <h5>{$L.l3838}</h5>
                <small data-param-source>{$L.l3839}</small>
                <ul data-targets>
                    {(cfg.targets ?? []).map((t, i, all) => {
                        const k = measured(t.kpi),
                            unit = byName(t.kpi)?.unit,
                            sug = suggest(t),
                            set = (v: number) => ((t.value = v), touch());
                        return (
                            <li>
                                <div data-target-row>
                                    {kpiSelect(t.kpi, (v) => {
                                        t.kpi = v;
                                        const o = byName(v);
                                        t.op = o?.sense == "max" ? ">=" : "<=";
                                        t.value = suggest(t);
                                    })}
                                    <select
                                        class="vp:select vp:w-20 vp:select-sm"
                                        value={t.op}
                                        onchange={(e: Event) => (
                                            (t.op = (e.target as HTMLSelectElement).value as "<=" | ">="),
                                            touch()
                                        )}
                                    >
                                        <option value="<=">≤</option>
                                        <option value=">=">≥</option>
                                    </select>
                                    <input
                                        class={`vp:input vp:w-32 vp:input-sm ${t.value === null || t.value === undefined || Number.isNaN(t.value) ? "vp:input-warning" : ""}`}
                                        type="number"
                                        step="any"
                                        placeholder={sug === null ? "" : String(sug)}
                                        value={t.value ?? ""}
                                        oninput={(e: Event) => {
                                            const raw = (e.target as HTMLInputElement).value;
                                            t.value = raw === "" ? null : +raw;
                                            touch();
                                        }}
                                    />
                                    <small>{unit}</small>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-ghost vp:btn-xs"
                                        title={$L.l3835}
                                        onclick={() => (all.splice(i, 1), touch())}
                                    >
                                        <i class="vp:i-[hugeicons--cancel-01]" />
                                    </button>
                                </div>
                                {k ? (
                                    <div data-target-hints>
                                        <small>{$L.l4099}</small>
                                        {k.baseline !== null && k.baseline !== undefined && (
                                            <button
                                                type="button"
                                                data-hint
                                                onclick={() => set(nice(k.baseline!, t.op))}
                                                title={$L.l4103}
                                            >
                                                {$L.l4100} {fmtT(k.baseline, unit)}
                                            </button>
                                        )}
                                        {k.optimized !== null && k.optimized !== undefined && (
                                            <button
                                                type="button"
                                                data-hint="plan"
                                                onclick={() => set(nice(k.optimized!, t.op))}
                                                title={$L.l4103}
                                            >
                                                {$L.l4101} {fmtT(k.optimized, unit)}
                                            </button>
                                        )}
                                        {k.optimized !== null && k.optimized !== undefined && unit != "%" && (
                                            <button
                                                type="button"
                                                data-hint="stretch"
                                                onclick={() =>
                                                    set(nice(k.optimized! * (t.op == "<=" ? 0.95 : 1.05), t.op))
                                                }
                                                title={$L.l4104}
                                            >
                                                {$L.l4102}{" "}
                                                {fmtT(nice(k.optimized! * (t.op == "<=" ? 0.95 : 1.05), t.op), unit)}
                                            </button>
                                        )}
                                    </div>
                                ) : (
                                    <div data-target-hints>
                                        <small>{$L.l4105}</small>
                                        <button
                                            type="button"
                                            data-hint="plan"
                                            disabled={!!busy || !!running || runBlock() != null}
                                            onclick={() => execute(true)}
                                            title={runBlock() ?? $L.l4107}
                                        >
                                            <i
                                                class={
                                                    busy == "run" ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--play]"
                                                }
                                            />
                                            {$L.l4106}
                                        </button>
                                    </div>
                                )}
                            </li>
                        );
                    })}
                </ul>
                <div>
                    <button
                        type="button"
                        class="vp:btn vp:self-start vp:btn-xs"
                        onclick={() => {
                            const used = (cfg.targets ?? []).map((x) => x.kpi),
                                o = objs.slice(1).find((x) => !used.includes(x.name)) ?? objs[0],
                                t = {
                                    kpi: o.name,
                                    op: (o.sense == "max" ? ">=" : "<=") as "<=" | ">=",
                                    value: null as number | null,
                                };
                            t.value = suggest(t);
                            (cfg.targets ??= []).push(t);
                            touch();
                        }}
                    >
                        <i class="vp:i-[hugeicons--add-01]" />
                        {$L.l3840}
                    </button>
                </div>
            </section>
        );
    };

    const objectiveReport = (rep: ObjectiveReport, kpis: Array<Kpi>) => {
        const fmtK = (v: number | null | undefined, unit?: string) =>
            v === null || v === undefined
                ? "–"
                : fmt.value(
                      v,
                      unit == "%" ? "percent" : unit == "$" ? "currency" : "number",
                      unit == "%" || unit == "$" ? undefined : unit,
                  );
        void kpis;
        return (
            <section data-objective-report>
                <h4>{$L.l3841}</h4>
                <p>{rep.mode == "weighted" ? $L.l3842 : rep.mode == "single" ? $L.l3843 : $L.l3844}</p>
                <ol>
                    {rep.steps.map((st) => (
                        <li data-status={st.status}>
                            <span>{st.tieBreak ? $L.l3845 : st.sense == "max" ? $L.l3826 : $L.l3827}</span>
                            <b>{st.label}</b>
                            <span data-value>{st.status == "Skipped" ? $L.l3846 : fmtK(st.value, st.unit)}</span>
                            {!st.tieBreak && st.tolerance > 0 && (
                                <small>{$L.l3847.replace("%n%", String(st.tolerance))}</small>
                            )}
                            {st.note && <small>{st.note}</small>}
                        </li>
                    ))}
                </ol>
                {rep.targets.length > 0 && (
                    <ul data-target-results>
                        {rep.targets.map((t) => (
                            <li data-met={String(t.met)}>
                                <i
                                    class={
                                        t.met
                                            ? "vp:i-[hugeicons--checkmark-circle-02]"
                                            : t.met === false
                                              ? "vp:i-[hugeicons--cancel-circle]"
                                              : "vp:i-[hugeicons--help-circle]"
                                    }
                                />
                                <span>
                                    {t.label} {t.op == "<=" ? "≤" : "≥"} {fmtK(t.value, t.unit)}
                                </span>
                                <small>{t.met === null ? $L.l3848 : `${$L.l3849} ${fmtK(t.achieved, t.unit)}`}</small>
                            </li>
                        ))}
                    </ul>
                )}
            </section>
        );
    };

    const solverSection = (w: Workspace) => (
        <section data-params>
            <h4>{$L.l3759}</h4>
            <div>
                <label>
                    <span>{$L.l3761}</span>
                    <select
                        class="vp:select vp:w-full vp:select-sm"
                        value={
                            w.engines.some((x) => x.id == draft!.options.engine)
                                ? draft!.options.engine
                                : w.engines[0]?.id
                        }
                        onchange={(ev: Event) => {
                            draft!.options.engine = (ev.target as HTMLSelectElement).value;
                            dirty = true;
                        }}
                    >
                        {w.engines.map((x) => (
                            <option value={x.id} disabled={!x.available}>
                                {x.label}
                                {x.available ? "" : ` — ${$L.l3762}`}
                            </option>
                        ))}
                    </select>
                    <small data-param-source>
                        {w.engines.find((x) => x.id == draft!.options.engine)?.description ?? w.engines[0]?.description}
                    </small>
                    {w.engineNote && (
                        <small data-param-source>
                            <i class="vp:i-[hugeicons--information-circle]" /> {w.engineNote}
                        </small>
                    )}
                </label>
                <label>
                    <span>{$L.l3763}</span>
                    <select
                        class="vp:select vp:w-full vp:select-sm"
                        value={draft!.options.solver}
                        onchange={(ev: Event) => {
                            draft!.options.solver = (ev.target as HTMLSelectElement).value;
                            dirty = true;
                        }}
                    >
                        {w.solvers.map((x) => (
                            <option value={x.id} disabled={!x.available}>
                                {x.label}
                                {x.available ? "" : ` — ${$L.l4221}`}
                            </option>
                        ))}
                    </select>
                    <small data-param-source>
                        {w.solvers.find((x) => x.id == draft!.options.solver)?.description}{" "}
                        <a
                            href="#"
                            onclick={(e: Event) => (
                                e.preventDefault(),
                                $U.dialog.open(SolverSettings, {
                                    onChange: () => state.get({ options: { background: true } }).then(m.redraw),
                                })
                            )}
                        >
                            {$L.l4222}
                        </a>
                    </small>
                </label>
                <label>
                    <span>
                        {$L.l3764} <small>(s)</small>
                    </span>
                    <input
                        class="vp:input vp:w-full vp:input-sm"
                        type="number"
                        min="1"
                        max="300"
                        value={draft!.options.timeLimit}
                        oninput={(ev: Event) => {
                            draft!.options.timeLimit = +(ev.target as HTMLInputElement).value || 30;
                            dirty = true;
                        }}
                        // the solver allows 1–300 s: bring an out-of-range value back where people can see it
                        onchange={(ev: Event) => {
                            const input = ev.target as HTMLInputElement;
                            draft!.options.timeLimit = Math.min(300, Math.max(1, Math.round(+input.value || 30)));
                            input.value = String(draft!.options.timeLimit);
                        }}
                    />
                    <small data-param-source>{$L.l5998}</small>
                </label>
                <label>
                    <span>
                        {$L.l3765} <small>(%)</small>
                    </span>
                    <input
                        class="vp:input vp:w-full vp:input-sm"
                        type="number"
                        min="0"
                        max="50"
                        step="0.1"
                        value={Math.round(draft!.options.gapRel * 1000) / 10}
                        oninput={(ev: Event) => {
                            draft!.options.gapRel = (+(ev.target as HTMLInputElement).value || 0) / 100;
                            dirty = true;
                        }}
                    />
                    <small data-param-source>{$L.l3766}</small>
                </label>
            </div>
        </section>
    );

    const setup = (w: Workspace, s: Spec) => (
        <div data-setup>
            {whatIf && (
                <div data-whatif-banner>
                    <i class="vp:i-[hugeicons--test-tube-01]" />
                    <div>
                        <b>
                            {$L.l4145}: {whatIf.label}
                        </b>
                        <small>
                            {whatIf.changes} · {$L.l4146}
                        </small>
                    </div>
                    <button
                        type="button"
                        class="vp:btn vp:btn-square vp:btn-ghost vp:btn-xs"
                        onclick={() => (whatIf = null)}
                    >
                        <i class={$A.icons.ui.cancelX} />
                    </button>
                </div>
            )}
            {draft?.review && draft.review.length > 0 && reviewList(draft.review, draft.request, draft.templateReason)}
            <section data-intro>
                <p>{s.description}</p>
            </section>
            <h4 data-section-title>{$L.l3767}</h4>
            <p data-section-note>{$L.l3768}</p>
            {unpromoted().length > 0 && (
                <div data-promote>
                    <i class="vp:i-[hugeicons--information-circle]" />
                    {confirming == "promote" ? (
                        <>
                            <span>
                                {$L.l3807}
                                {/* four-eyes: whoever adds the columns can't certify that version, unless nobody else can */}
                                {ws()?.othersCanCertify && <> {$L.l6505}</>}
                            </span>
                            <button type="button" class="vp:btn vp:btn-xs vp:btn-primary" disabled={!!busy} onclick={promote}>
                                {$L.l3810}
                            </button>
                            <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" onclick={() => (confirming = "")}>
                                {$L.l080}
                            </button>
                        </>
                    ) : (
                        <>
                            <span>{$L.l3809.replace("%n%", String(unpromoted().length))}</span>
                            <button type="button" class="vp:btn vp:btn-xs" disabled={!!busy} onclick={() => (confirming = "promote")}>
                                {$L.l3810}
                            </button>
                        </>
                    )}
                </div>
            )}
            {s.datasets.map((d) => bindingCard(w, d))}
            {objectiveSection(s)}
            {paramsSection(s)}
            {solverSection(w)}
        </div>
    );

    const kpiTiles = (kpis: Array<Kpi>) => (
        <div data-kpis>
            {kpis.map((k) => {
                const b = k.baseline,
                    o = k.optimized,
                    has = b !== null && b !== undefined && o !== null && o !== undefined,
                    delta = has ? +o! - +b! : 0,
                    same = has && Math.abs(delta) < 1e-6,
                    good = k.better == "neutral" || same ? null : k.better == "lower" ? delta < 0 : delta > 0;
                return (
                    <div data-kpi>
                        <small>{k.label}</small>
                        <b>{fmt.value(o, k.format, k.unit)}</b>
                        {has && k.key != "no_disruption_cost" && (
                            <span data-delta={good === null ? "neutral" : good ? "better" : "worse"}>
                                {!same && (
                                    <i
                                        class={
                                            delta < 0
                                                ? "vp:i-[hugeicons--arrow-down-right-01]"
                                                : "vp:i-[hugeicons--arrow-up-right-01]"
                                        }
                                    />
                                )}
                                {same
                                    ? $L.l3769
                                    : `${delta > 0 ? "+" : "−"}${fmt.value(Math.abs(delta), k.format == "percent" ? "number" : k.format, k.format == "percent" ? "pts" : k.unit)}`}
                                {good !== null && <em>{good ? $L.l3770 : $L.l3771}</em>}
                            </span>
                        )}
                        {has && k.key != "no_disruption_cost" && (
                            <small data-baseline>
                                {$L.l3772} {fmt.value(b, k.format, k.unit)}
                            </small>
                        )}
                    </div>
                );
            })}
        </div>
    );

    const gantt = (chart: any) => {
        const rows: Array<any> = chart.rows.filter((r: any) => r.legs.length || r.aog),
            times = rows
                .flatMap((r: any) => [
                    ...r.legs.flatMap((l: any) => [l.dep, l.arr]),
                    ...(r.aog ? [r.aog.start, r.aog.end] : []),
                ])
                .map((t: string) => +new Date(t)),
            legTimes = rows.flatMap((r: any) => r.legs.flatMap((l: any) => [+new Date(l.dep), +new Date(l.arr)]));
        if (!legTimes.length) return null;
        const start = Math.min(...legTimes) - 30 * 60000,
            end = Math.max(...legTimes) + 30 * 60000,
            span = end - start,
            pct = (t: number) => `${Math.max(0, Math.min(100, ((t - start) / span) * 100))}%`,
            width = (a: number, b: number) =>
                `${Math.max(0.3, ((Math.min(b, end) - Math.max(a, start)) / span) * 100)}%`,
            hours: Array<number> = [];
        void times;
        // several days (or months) in one chart smeared the labels together ("SepSepSep…"): pick the smallest step
        // that keeps about ten labels, and show dates only once a step is a day or more
        const H = 3600000,
            multiDay = span > 26 * H,
            step = [2, 6, 12, 24, 48, 168, 336, 720, 2160].map((h) => h * H).find((st) => span / st <= 10) ?? 2160 * H,
            dayTicks = step >= 24 * H;
        // ticks on local clock hours (and local midnight for day steps), not on UTC multiples
        const off = new Date(start).getTimezoneOffset() * 60000;
        for (let h = Math.ceil((start - off) / step) * step + off; h <= end; h += step) hours.push(h);
        const hm = (t: number) =>
                new Date(t).toLocaleTimeString(undefined, { hour: "2-digit", minute: "2-digit", hour12: false }),
            tick = (t: number) =>
                dayTicks
                    ? new Date(t).toLocaleDateString(undefined, { month: "short", day: "numeric" })
                    : multiDay
                      ? new Date(t).toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit", hour12: false })
                      : hm(t),
            palette = $U.color.palette();
        return (
            <figure
                data-gantt
                style={`--vp-planned:${palette[0]};--vp-swapped:${palette[1]};--vp-other:${$U.color.isDark() ? $A.colors.other.dark : $A.colors.other.light}`}
            >
                <figcaption>
                    <b>{chart.title}</b>
                    <span data-legend>
                        <span>
                            <i data-swatch="planned" />
                            {$L.l3773}
                        </span>
                        <span>
                            <i data-swatch="swapped" />
                            {$L.l3774}
                        </span>
                        <span>
                            <i data-swatch="delayed" />
                            {$L.l3775}
                        </span>
                        <span>
                            <i data-swatch="aog" />
                            {$L.l3776}
                        </span>
                    </span>
                </figcaption>
                <div data-axis>
                    <span />
                    <div>
                        {hours.map((h) => (
                            <small style={`left:${pct(h)}`}>{tick(h)}</small>
                        ))}
                    </div>
                </div>
                <div data-rows>
                    {rows.map((r: any) => (
                        <div data-row>
                            <span>
                                <b>{r.tail}</b>
                                <small>{r.type}</small>
                            </span>
                            <div data-track>
                                {hours.map((h) => (
                                    <i data-tick style={`left:${pct(h)}`} />
                                ))}
                                {r.aog && (
                                    <span
                                        data-aog
                                        style={`left:${pct(+new Date(r.aog.start))};width:${width(+new Date(r.aog.start), +new Date(r.aog.end))}`}
                                        title={`${r.aog.label}: ${hm(+new Date(r.aog.start))}–${hm(+new Date(r.aog.end))}`}
                                    />
                                )}
                                {r.legs.map((l: any) => {
                                    const a = +new Date(l.dep),
                                        b = +new Date(l.arr);
                                    return (
                                        <span
                                            data-leg={l.swapped ? "swapped" : "planned"}
                                            data-delayed={String(l.delay > 0)}
                                            style={`left:${pct(a)};width:${width(a, b)}`}
                                            title={`${l.flight} ${l.from}→${l.to} · ${hm(a)}–${hm(b)}${l.delay ? ` · ${$L.l3777.replace("%n%", l.delay)}` : ""}${l.swapped ? ` · ${$L.l3774}` : ""}`}
                                        >
                                            {/* a bar too narrow for its label showed "A…": the label lives in the tooltip then */}
                                            {((b - a) / span) * 100 >= 3 && <small>{l.flight}</small>}
                                        </span>
                                    );
                                })}
                            </div>
                        </div>
                    ))}
                </div>
            </figure>
        );
    };

    const bars = (chart: any) => {
        const palette = $U.color.palette(),
            grey = $U.color.isDark() ? $A.colors.other.dark : $A.colors.other.light,
            color = (role: string) => (role == "optimized" ? palette[0] : role == "baseline" ? palette[1] : grey);
        const option = {
            grid: { left: 56, right: 16, top: 40, bottom: chart.categories.length > 8 ? 70 : 32 },
            legend: { top: 0, left: 0, itemWidth: 12, itemHeight: 12, icon: "roundRect" },
            tooltip: {
                trigger: "axis",
                axisPointer: { type: "shadow" },
                valueFormatter: (v: number) => `${fmt.num(v)} ${chart.unit ?? ""}`,
            },
            xAxis: {
                type: "category",
                data: chart.categories,
                axisLabel: { rotate: chart.categories.length > 8 ? 40 : 0, interval: 0 },
            },
            yAxis: { type: "value", splitNumber: 4 },
            series: chart.series.map((s: any) => ({
                name: s.name,
                type: "bar",
                data: s.values,
                barMaxWidth: 18,
                barGap: "15%",
                itemStyle: { color: color(s.role), borderRadius: [4, 4, 0, 0], borderColor: "transparent" },
                emphasis: { focus: "series" },
            })),
        };
        return (
            <figure data-bars>
                <figcaption>
                    <b>{chart.title}</b>
                    {chart.unit && <small class="vp:opacity-60">{chart.unit}</small>}
                </figcaption>
                <div>{m(ChartBoard, { option: option as any })}</div>
            </figure>
        );
    };

    const tableView = (t: Table) => {
        const rows = t.rows.slice(0, 500);
        return (
            <div data-table>
                {t.note && <p>{t.note}</p>}
                <div>
                    <table>
                        <thead>
                            <tr>
                                {t.columns.map((c) => (
                                    <th data-type={c.type}>{c.label}</th>
                                ))}
                            </tr>
                        </thead>
                        <tbody>
                            {rows.map((r) => (
                                <tr>
                                    {t.columns.map((c) => (
                                        <td
                                            data-type={c.type}
                                            data-action={
                                                c.key == "action" ? String(r[c.key] ?? "").split(" ")[0] : undefined
                                            }
                                        >
                                            {fmt.cell(r[c.key], c.type)}
                                        </td>
                                    ))}
                                </tr>
                            ))}
                            {rows.length == 0 && (
                                <tr>
                                    <td colspan={t.columns.length}>{$L.l3778}</td>
                                </tr>
                            )}
                        </tbody>
                    </table>
                </div>
                {t.rows.length > rows.length && (
                    <small>{$L.l3779.replace("%n%", String(rows.length)).replace("%of%", String(t.rows.length))}</small>
                )}
            </div>
        );
    };

    /** Where the run's time went: reading the inputs, building the model, HiGHS, and what came out. */
    const timeline = (r: Run) => {
        const ms = (x?: number) =>
            x === undefined || x === null ? "–" : x < 1000 ? `${Math.round(x)} ms` : `${(x / 1000).toFixed(2)} s`;
        const reads = r.steps.filter((x) => x.kind == "read"),
            solve = r.steps.find((x) => x.kind == "solve"),
            readMs = reads.reduce((a, x) => a + (x.ms ?? 0), 0),
            readRows = reads.reduce((a, x) => a + (x.rows ?? 0), 0),
            detail = solve?.detail ?? "",
            highs = Number(/·\s*([\d.]+)\s*s\s*(?:·|$)/.exec(detail)?.[1] ?? NaN) * 1000,
            solveMs = Number.isFinite(highs) ? highs : (solve?.ms ?? 0),
            buildMs = Math.max(0, (solve?.ms ?? 0) - solveMs),
            vars = /([\d,]+) variables/.exec(detail)?.[1],
            cons = /([\d,]+) constraints/.exec(detail)?.[1],
            ints = /\(([\d,]+) integer\)/.exec(detail)?.[1],
            gap = /gap ([\d.]+%)/.exec(detail)?.[1],
            totalMs = new Date(r.finishedAt).getTime() - new Date(r.startedAt).getTime(),
            otherMs = Math.max(0, totalMs - readMs - (solve?.ms ?? 0)),
            out = r.result?.tables ?? [],
            outRows = out.filter((t) => t.key != "rules").reduce((a, t) => a + t.rows.length, 0),
            // "PostgreSQL · Acme Air operations · postgresql": the platform in words, and only when the name doesn't already say it
            platform = platformLabel(reads[0]?.platform),
            via = reads[0]
                ? `${reads[0].connection ?? ""}${platform && !(reads[0].connection ?? "").toLowerCase().includes(platform.toLowerCase()) ? ` · ${platform}` : ""}`
                : "",
            pct = (x: number) => `${Math.max(totalMs > 0 ? (x / totalMs) * 100 : 0, x > 0 ? 1.5 : 0)}%`;
        if (!solve && !reads.length) return null;
        return (
            <section data-timeline>
                <header>
                    <h4>{$L.l4180}</h4>
                    <small>
                        {$L.l4181} <b>{ms(totalMs)}</b>
                    </small>
                </header>
                <div data-bar title={$L.l4182}>
                    <span data-seg="read" style={{ width: pct(readMs) }} />
                    <span data-seg="build" style={{ width: pct(buildMs) }} />
                    <span data-seg="solve" style={{ width: pct(solveMs) }} />
                    <span data-seg="other" style={{ width: pct(otherMs) }} />
                </div>
                <ol data-phases>
                    <li data-seg="read">
                        <i class="vp:i-[hugeicons--database-01]" />
                        <b>{$L.l4183}</b>
                        <em>{ms(readMs)}</em>
                        <small>
                            {$L.l4184.replace("%t%", String(reads.length)).replace("%r%", readRows.toLocaleString())}
                        </small>
                        <small>{via}</small>
                    </li>
                    <li data-seg="build">
                        <i class="vp:i-[hugeicons--structure-03]" />
                        <b>{$L.l4185}</b>
                        <em>{ms(buildMs)}</em>
                        <small>{vars ? $L.l4186.replace("%v%", vars).replace("%c%", cons ?? "?") : ""}</small>
                        {/* no model statistics: the run stopped before the model was built, so it is neither LP nor MIP */}
                        <small>{ints ? $L.l4187.replace("%i%", ints) : vars ? $L.l4188 : $L.l6454}</small>
                    </li>
                    <li data-seg="solve">
                        <i class="vp:i-[hugeicons--calculator-01]" />
                        <b>{$L.l4189}</b>
                        <em>{ms(solveMs)}</em>
                        <small>
                            {r.result?.stats?.comparison
                                ? $L.l4234
                                      .replace(
                                          "%n%",
                                          String(
                                              // every solver that ran (as in the comparison table), not only those with a plan
                                              r.result.stats.comparison.filter(
                                                  (x: any) =>
                                                      (x.objective !== null && x.objective !== undefined) || x.seconds > 0,
                                              ).length,
                                          ),
                                      )
                                      .replace(
                                          "%s%",
                                          r.result.stats.comparison.find((x: any) => x.chosen)?.solver ?? "–",
                                      )
                                : `${r.result?.stats?.solver ?? "HiGHS"} · ${runStatusLabel(r.status)}${gap ? ` · gap ${gap}` : ""}`}
                        </small>
                        <small>{$L.l4190}</small>
                    </li>
                    <li data-seg="out">
                        <i class="vp:i-[hugeicons--table-02]" />
                        <b>{$L.l4191}</b>
                        <em>{outRows.toLocaleString()}</em>
                        <small>
                            {out
                                .filter((t) => t.key != "rules")
                                .map((t) => `${t.title} ${t.rows.length.toLocaleString()}`)
                                .join(" · ")}
                        </small>
                        <small>
                            {r.published?.length
                                ? $L.l4192.replace("%t%", r.published.map((x) => x.target).join(", "))
                                : $L.l4193}
                        </small>
                    </li>
                </ol>
            </section>
        );
    };

    /** Every solver's result on the same model (Compare all solvers): the kept plan first, then the rest. */
    const comparison = (r: Run) => {
        let rows = (r.result?.stats?.comparison ?? []) as Array<{
            solver: string;
            solverId: string;
            version?: string;
            status: string;
            objective: number | null;
            seconds: number;
            gap: number | null;
            note?: string;
            chosen?: boolean;
            url?: string;
            wall?: number;
        }>;
        if (!rows.length) return null;
        // solvers that weren't set up (or are left out of Compare all, like a billed GPU job) are named once below the
        // table instead of filling it with empty rows
        const skipped = rows.filter((x) => x.status == "Not available" || (x.objective == null && /cuopt/i.test(x.solverId ?? "")));
        rows = rows.filter((x) => !skipped.includes(x));
        if (!rows.length) return null;
        const unit = r.result?.objective?.unit,
            best = rows.find((x) => x.chosen),
            maxSec = Math.max(...rows.map((x) => x.seconds), 0.001),
            sorted = [...rows].sort(
                (a, b) =>
                    Number(!!b.chosen) - Number(!!a.chosen) ||
                    (a.objective === null ? 1 : 0) - (b.objective === null ? 1 : 0) ||
                    a.seconds - b.seconds,
            );
        return (
            <section data-solver-compare>
                <header>
                    <h4>{$L.l4223}</h4>
                    <small>{$L.l4224.replace("%n%", String(rows.length)).replace("%s%", best?.solver ?? "–")}</small>
                </header>
                <table>
                    <thead>
                        <tr>
                            <th>{$L.l4225}</th>
                            <th>{$L.l4226}</th>
                            <th>{$L.l4227}</th>
                            <th>{$L.l4228}</th>
                            <th>{$L.l4229}</th>
                            <th>{$L.l4230}</th>
                        </tr>
                    </thead>
                    <tbody>
                        {sorted.map((x) => {
                            const diff =
                                best && x.objective !== null && best.objective !== null
                                    ? x.objective - best.objective
                                    : null;
                            return (
                                <tr
                                    data-chosen={x.chosen ? "" : undefined}
                                    data-ran={x.objective !== null ? "" : undefined}
                                >
                                    <td>
                                        <b>{x.solver}</b>
                                        {x.chosen && <span data-kept>{$L.l4231}</span>}
                                        <small>{x.version}</small>
                                    </td>
                                    <td>
                                        <span data-status={x.status}>{runStatusLabel(x.status)}</span>
                                    </td>
                                    <td data-num>
                                        {x.objective === null ? "–" : fmt.value(x.objective, undefined, unit)}
                                    </td>
                                    <td data-num>
                                        {diff === null ? (
                                            ""
                                        ) : Math.abs(diff) < 0.005 ? (
                                            <em data-same>{$L.l4232}</em>
                                        ) : (
                                            <em>+{fmt.value(diff, undefined, unit)}</em>
                                        )}
                                    </td>
                                    <td>
                                        {x.objective !== null && (
                                            <div data-time>
                                                <span
                                                    style={{ width: `${Math.max(2, (x.seconds / maxSec) * 100)}%` }}
                                                />
                                                <b>
                                                    {x.seconds < 1
                                                        ? `${Math.round(x.seconds * 1000)} ms`
                                                        : `${x.seconds.toFixed(2)} s`}
                                                </b>
                                            </div>
                                        )}
                                    </td>
                                    <td>
                                        <small>
                                            {x.gap !== null && x.gap !== undefined
                                                ? `gap ${(x.gap * 100).toFixed(2)}%`
                                                : ""}
                                            {x.gap !== null && x.gap !== undefined && x.note ? " · " : ""}
                                            {x.note}
                                        </small>
                                        {x.url && (
                                            <a data-run-link href={x.url} target="_blank" rel="noopener">
                                                {$L.l4250} <i class={$A.icons.ui.external} />
                                            </a>
                                        )}
                                    </td>
                                </tr>
                            );
                        })}
                    </tbody>
                </table>
                <p data-compare-note>{$L.l4233}</p>
                {skipped.length > 0 && (
                    <p data-compare-note title={skipped.map((x) => `${x.solver}: ${x.note ?? x.status}`).join("\n")}>
                        {$L.l5721} {skipped.map((x) => x.solver).join(", ")}
                    </p>
                )}
            </section>
        );
    };

    const trace = (r: Run) => (
        <section data-trace>
            <h4>{$L.l3780}</h4>
            <ol>
                {r.steps.map((s, i) => (
                    <li data-status={s.status} data-kind={s.kind}>
                        <i
                            class={
                                s.kind == "read"
                                    ? "vp:i-[hugeicons--database-01]"
                                    : s.kind == "solve"
                                      ? "vp:i-[hugeicons--calculator-01]"
                                      : s.status == "error"
                                        ? "vp:i-[hugeicons--alert-02]"
                                        : "vp:i-[hugeicons--checkmark-badge-01]"
                            }
                        />
                        <div>
                            <b>{s.label}</b>
                            {s.detail && <small>{s.detail}</small>}
                            {s.columns && (
                                <div data-columns>
                                    {s.columns.map((c) => (
                                        <span>
                                            {c.field} ← <code>{c.column}</code>
                                            {c.property ? (
                                                <em data-kind="property">{c.property}</em>
                                            ) : (
                                                <em data-kind="column">{$L.l3748}</em>
                                            )}
                                        </span>
                                    ))}
                                </div>
                            )}
                            {s.sql && (
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-ghost vp:btn-xs"
                                    onclick={() => (showSql[i] = !showSql[i])}
                                >
                                    {showSql[i] ? $L.l3781 : $L.l3782}
                                </button>
                            )}
                            {s.sql && showSql[i] && <pre>{s.sql}</pre>}
                        </div>
                        {s.rows !== undefined && s.rows !== null && (
                            <small data-ms>{s.rows.toLocaleString()} rows</small>
                        )}
                        {s.ms !== undefined && s.ms !== null && (
                            <small data-ms>
                                {s.ms < 1000 ? `${Math.round(s.ms)} ms` : `${(s.ms / 1000).toFixed(1)} s`}
                            </small>
                        )}
                    </li>
                ))}
            </ol>
        </section>
    );

    const explainName = (kind?: string) => (kind == "tradeoff" ? $L.l14272 : kind == "conflict" ? $L.l14273 : $L.l14271);
    /** a run behind a bar, a point or a suggestion: the link keeps ?run= so the browser's back button returns */
    const openRunLink = (key: string) =>
        attrs.focus ? m.route.set(m.route.get().split("?")[0], { run: key }) : loadRun(key);
    const openScenarioLink = (key: string, runKey?: string) =>
        attrs.focus
            ? m.route.set($V.routes.list.decisioniqscenario.replace(":id", String(productId)).replace(":scenario", key), runKey ? { run: runKey } : {})
            : open(key);

    const results = (r: Run) => {
        const res = r.result,
            tables = res?.tables ?? [],
            current = tables.find((t) => t.key == tableTab) ?? tables[0];
        return (
            <div data-results>
                <header data-run-head data-status={r.status}>
                    <div>
                        <b>{r.scenarioName}</b>
                        <small>
                            {$L.l3783.replace("%date%", fmt.time(r.startedAt)).replace("%by%", r.by || "")} ·{" "}
                            {$L.l3784.replace("%v%", String(r.ontology?.version ?? ""))}
                        </small>
                    </div>
                    <span
                        class={`vp:badge ${r.status == "optimal" ? "vp:badge-success" : r.status == "feasible" ? "vp:badge-warning" : "vp:badge-error"}`}
                    >
                        {runStatusLabel(r.status)}
                    </span>
                    {(r.status == "optimal" || r.status == "feasible") && canRun() && (
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            data-publish
                            onclick={() =>
                                $U.dialog.open(PublishPlan, {
                                    productId,
                                    runKey: r._key,
                                    scenario: r.scenarioName,
                                    onPublished: () => loadRun(r._key, true),
                                })
                            }
                        >
                            <i class="vp:i-[hugeicons--upload-square-02]" />
                            {$L.l4143}
                        </button>
                    )}
                </header>
                {!!r.published?.length && (
                    <p data-published>
                        <i class="vp:i-[hugeicons--checkmark-circle-02]" />
                        {r.published.map((p) => (
                            <span
                                title={`${p.connection} · ${new Date(p.at).toLocaleString()}${p.by ? " · " + p.by : ""}`}
                            >
                                {$L.l4144.replace("%t%", p.target)} · {p.rows.toLocaleString()} {$L.l4139}
                            </span>
                        ))}
                    </p>
                )}
                {r.error && <div class="vp:alert vp:text-sm vp:alert-error">{r.error}</div>}
                {timeline(r)}
                {comparison(r)}
                {res?.objective && (
                    <div data-headline>
                        <small>{res.objective.label}</small>
                        <div>
                            <b>{fmt.value(res.objective.optimized, undefined, res.objective.unit)}</b>
                            <span>
                                {$L.l3788} {fmt.value(res.objective.baseline, undefined, res.objective.unit)}
                            </span>
                            {res.objective.baseline > res.objective.optimized && (
                                <em>
                                    {$L.l3789
                                        .replace(
                                            "%v%",
                                            fmt.value(
                                                res.objective.baseline - res.objective.optimized,
                                                undefined,
                                                res.objective.unit,
                                            ),
                                        )
                                        .replace(
                                            "%p%",
                                            fmt.num(
                                                ((res.objective.baseline - res.objective.optimized) /
                                                    Math.max(1, res.objective.baseline)) *
                                                    100,
                                                0,
                                            ),
                                        )}
                                </em>
                            )}
                        </div>
                    </div>
                )}
                {res?.objectiveReport && objectiveReport(res.objectiveReport, res.kpis ?? [])}
                {res?.kpis && kpiTiles(res.objective ? res.kpis.filter((k) => k.key != "total_cost") : res.kpis)}
                {r.explainJob && (
                    <p data-explain-origin>
                        <i class="vp:i-[hugeicons--information-circle]" />
                        {$L.l14310.replace("%job%", explainName(r.explainKind)).replace("%variant%", r.variant ?? "")}
                        {r.explainBase && (
                            <button type="button" class="vp:btn vp:btn-xs" data-explain-back onclick={() => openRunLink(r.explainBase!)}>
                                {$L.l14311}
                            </button>
                        )}
                    </p>
                )}
                {[
                    m(RunExplain, {
                        key: r._key,
                        productId,
                        runKey: r._key,
                        status: r.status,
                        canRun: canRun(),
                        nested: !!r.explainJob,
                        onOpenRun: openRunLink,
                        onOpenScenario: openScenarioLink,
                    }),
                ]}
                {!!res?.insights?.length && (
                    <section data-insights>
                        <h4>{$L.l3790}</h4>
                        <ul>
                            {res.insights.map((i) => (
                                <li>{i}</li>
                            ))}
                        </ul>
                    </section>
                )}
                {!!res?.warnings?.length && (
                    <div class="vp:alert vp:text-sm vp:alert-warning">
                        <ul>
                            {res.warnings.map((wn) => (
                                <li>{wn}</li>
                            ))}
                        </ul>
                    </div>
                )}
                {(res?.charts ?? []).map((c) => (c.kind == "gantt" ? gantt(c) : c.kind == "bars" ? bars(c) : null))}
                {tables.length > 0 && (
                    <section data-tables>
                        <div role="tablist" class="vp:tabs-border vp:tabs">
                            {tables.map((t) => (
                                <button
                                    type="button"
                                    role="tab"
                                    class={`vp:tab ${current?.key == t.key ? "vp:tab-active" : ""}`}
                                    onclick={() => (tableTab = t.key)}
                                >
                                    {t.title}
                                    <small>{t.rows.length}</small>
                                </button>
                            ))}
                        </div>
                        {current && tableView(current)}
                    </section>
                )}
                {trace(r)}
                {m(RunModel, {
                    productId,
                    runKey: r._key,
                    template: draft?.template ?? "",
                    templateName: spec(draft?.template)?.name ?? "",
                    model: r.result?.model,
                })}
                {!!res?.params?.length && (
                    <section data-used-params>
                        <h4>{$L.l3791}</h4>
                        <ul>
                            {res.params.map((p) => (
                                <li>
                                    <span>{p.label}</span>
                                    <b>
                                        {p.value === null || p.value === undefined
                                            ? "–"
                                            : typeof p.value == "number"
                                              ? fmt.num(p.value, 2)
                                              : String(p.value)}
                                        {p.unit ? ` ${p.unit}` : ""}
                                    </b>
                                    <small>
                                        {p.source == "user"
                                            ? $L.l3755
                                            : p.source.startsWith("data:")
                                              ? $L.l3792
                                              : $L.l3758}
                                    </small>
                                </li>
                            ))}
                        </ul>
                    </section>
                )}
                {!!res?.dataChecks?.length && (
                    <section data-checks>
                        <h4>{$L.l3793}</h4>
                        <ul>
                            {res.dataChecks.map((c) => (
                                <li data-status={c.status}>
                                    <i
                                        class={
                                            c.status == "ok"
                                                ? "vp:i-[hugeicons--checkmark-circle-02]"
                                                : "vp:i-[hugeicons--alert-02]"
                                        }
                                    />
                                    <span>
                                        <b>{c.label}</b> · {c.check}
                                    </span>
                                    <small>{c.detail}</small>
                                </li>
                            ))}
                        </ul>
                    </section>
                )}
            </div>
        );
    };

    /** Why the scenario can't run (or measure) right now, or null when it can: the same rules as the Run button. */
    const runBlock = (): string | null => {
        const w = ws(),
            s = draft ? spec(draft.template) : null;
        if (!w || !s) return "";
        if (!canRun()) return $L.l4174;
        if (!w.ontology?.certified) return $L.l3726;
        const incomplete = s.datasets.some((d) => {
            const b = draft!.bindings.find((x) => x.dataset == d.name);
            return d.required && (!b?.entityKey || d.fields.some((f) => f.required && !b.fields[f.name]));
        });
        return incomplete ? $L.l3800 : null;
    };

    const editor = (w: Workspace) => {
        const s = spec(draft!.template);
        if (!s) return <div class="vp:alert vp:alert-warning">{$L.l3794}</div>;
        const certified = !!w.ontology?.certified,
            incomplete = s.datasets.some((d) => {
                const b = draft!.bindings.find((x) => x.dataset == d.name);
                return d.required && (!b?.entityKey || d.fields.some((f) => f.required && !b.fields[f.name]));
            });
        return (
            <section data-editor>
                <header>
                    <input
                        class="vp:input vp:font-semibold vp:input-sm"
                        value={draft!.name}
                        maxlength={120}
                        aria-label={$L.l3795}
                        oninput={(ev: Event) => {
                            draft!.name = (ev.target as HTMLInputElement).value;
                            dirty = true;
                        }}
                    />
                    <span class="vp:badge vp:badge-ghost vp:badge-sm">
                        {s.name} · {s.problem}
                    </span>
                    <div class="vp:join" data-views>
                        <button
                            type="button"
                            class={`vp:join-item vp:btn vp:btn-sm ${view == "setup" ? "vp:btn-active" : ""}`}
                            onclick={() => (view = "setup")}
                        >
                            {$L.l3796}
                        </button>
                        <button
                            type="button"
                            class={`vp:join-item vp:btn vp:btn-sm ${view == "results" ? "vp:btn-active" : ""}`}
                            disabled={!run}
                            onclick={() => (view = "results")}
                        >
                            {$L.l3797}
                        </button>
                    </div>
                    <div data-actions>
                        {draft!._key && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-sm"
                                data-share-button
                                title={$L.l4159}
                                onclick={() =>
                                    $U.dialog.open(ShareScenario, {
                                        productId,
                                        scenarioKey: draft!._key,
                                        name: draft!.name,
                                        onShared: (n: number) => ((sharedCount = n), m.redraw()),
                                    })
                                }
                            >
                                <i class="vp:i-[solar--share-linear]" />
                                {$L.l4177}
                                {sharedCount > 0 && (
                                    <span class="vp:badge vp:badge-xs vp:badge-primary">{sharedCount}</span>
                                )}
                            </button>
                        )}
                        {access == "owner" &&
                            draft!._key &&
                            (confirming == "delete" ? (
                                <span data-confirm-delete class="vp:flex vp:items-center vp:gap-1 vp:text-xs" role="alert">
                                    <span>{$L.l3760}</span>
                                    <button type="button" class="vp:btn vp:btn-error vp:btn-sm" disabled={!!busy} onclick={remove}>
                                        {$L.l045}
                                    </button>
                                    <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={() => (confirming = "")}>
                                        {$L.l080}
                                    </button>
                                </span>
                            ) : (
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-ghost vp:btn-sm"
                                    disabled={!!busy}
                                    onclick={() => (confirming = "delete")}
                                    title={$L.l3798}
                                    aria-label={$L.l3798}
                                >
                                    <i class="vp:i-[hugeicons--delete-02]" />
                                </button>
                            ))}
                        <button
                            type="button"
                            class="vp:btn vp:btn-sm"
                            disabled={!!busy || !dirty || !canRun()}
                            onclick={() => save().catch(() => undefined)}
                        >
                            {busy == "save" && <i class={$A.icons.ui.spinnerRing} />}
                            {$L.l3799}
                        </button>
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            disabled={!!busy || !!running || !certified || incomplete || !canRun() || !draft!._key}
                            title={
                                !draft!._key
                                    ? $L.l14265
                                    : !canRun()
                                      ? $L.l4174
                                      : !certified
                                        ? $L.l3726
                                        : incomplete
                                          ? $L.l3800
                                          : ""
                            }
                            onclick={() => execute()}
                        >
                            {busy == "run" || running ? (
                                <i class={$A.icons.ui.spinnerRing} />
                            ) : (
                                <i class="vp:i-[hugeicons--play]" />
                            )}
                            {busy == "run" || running ? $L.l3801 : $L.l3802}
                        </button>
                    </div>
                </header>
                {newer && (
                    <div data-newer-run>
                        <i class="vp:i-[hugeicons--notification-01]" />
                        <span>
                            <b>{$L.l4251}</b>{" "}
                            {$L.l4252.replace("%by%", newer.by ?? "").replace("%at%", fmt.time(newer.startedAt))}
                        </span>
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-xs"
                            onclick={() => (loadRun(newer!.key), (newer = null))}
                        >
                            {$L.l4253}
                        </button>
                        <button
                            type="button"
                            class="vp:btn vp:btn-square vp:btn-ghost vp:btn-xs"
                            onclick={() => (newer = null)}
                        >
                            <i class={$A.icons.ui.cancelX} />
                        </button>
                    </div>
                )}
                {!canRun() && (
                    <div data-view-only>
                        <i class="vp:i-[solar--eye-linear]" />
                        <span>
                            <b>{$L.l4178}</b> {$L.l4179.replace("%o%", draft!.createdBy ?? "the owner")}
                        </span>
                    </div>
                )}
                {(running || busy == "run") && (
                    <div data-running>
                        <i class={$A.icons.ui.spinnerRing} />
                        <div>
                            <b>
                                {$L.l4256} · {elapsed(running?.at ?? new Date().toISOString())}
                            </b>
                            <small>
                                {running?.phase || $L.l3803}
                                {running?.by && busy != "run" ? ` · ${$L.l4257.replace("%by%", running.by)}` : ""}
                            </small>
                            <span data-progress>
                                {[1, 2, 3, 4].map((i) => (
                                    <i
                                        data-done={(running?.step ?? 0) > i ? "" : undefined}
                                        data-now={(running?.step ?? 0) == i ? "" : undefined}
                                    />
                                ))}
                            </span>
                        </div>
                    </div>
                )}
                {view == "setup" ? setup(w, s) : run ? results(run) : null}
                {runs.length > 0 && (
                    <section data-history>
                        <h4>{$L.l3804}</h4>
                        <ul>
                            {running && !runs.some((x) => x.key == running!.runKey) && (
                                <li>
                                    <button type="button" disabled data-running-row>
                                        <span>{fmt.time(running.at)}</span>
                                        <span>{running.by}</span>
                                        <span data-run="running">
                                            <i class={$A.icons.ui.spinnerRing} /> {$L.l4256}
                                        </span>
                                        <b>{elapsed(running.at)}</b>
                                    </button>
                                </li>
                            )}
                            {runs.map((x) => (
                                <li>
                                    <button
                                        type="button"
                                        aria-current={String(run?._key == x.key)}
                                        onclick={() => loadRun(x.key)}
                                    >
                                        <span>{fmt.time(x.startedAt)}</span>
                                        <span>{x.by}</span>
                                        <span data-run={x.status}>{runStatusLabel(x.status)}</span>
                                        <b>
                                            {x.optimized !== undefined && x.optimized !== null
                                                ? fmt.value(x.optimized, undefined, x.unit)
                                                : "–"}
                                        </b>
                                    </button>
                                </li>
                            ))}
                        </ul>
                    </section>
                )}
            </section>
        );
    };

    // A run started elsewhere (another tab, a colleague, PulseIQ, the API) shows up when the page is looked at again:
    // on returning to the tab, the open scenario is re-read and a newer run is offered.
    let newer: RunItem | null = null;
    const checkForNewRuns = () => {
        if (document.visibilityState != "visible" || !selected || !draft?._key || busy) return;
        const key = draft._key;
        api<{ scenario: Scenario; runs: Array<RunItem> }>(ep().decisionScenario, "GET", { id: productId, key })
            .then((d) => {
                if (draft?._key != key) return;
                const latest = d.runs?.[0];
                if (latest && !runs.some((x) => x.key == latest.key)) {
                    runs = d.runs;
                    draft.lastRun = d.scenario.lastRun;
                    if (run?._key != latest.key) newer = latest;
                    m.redraw();
                }
            })
            .catch(() => undefined);
    };
    const onFocus = () => checkForNewRuns();

    /** closing or reloading the tab with unsaved Setup changes asks first (the browser's own prompt) */
    const onLeaveTab = (e: BeforeUnloadEvent) => {
        if (!dirty) return;
        e.preventDefault();
        e.returnValue = "";
    };

    return {
        oncreate: () => {
            document.addEventListener("visibilitychange", onFocus);
            window.addEventListener("focus", onFocus);
            window.addEventListener("beforeunload", onLeaveTab);
        },
        onremove: () => {
            stopPolling();
            document.removeEventListener("visibilitychange", onFocus);
            window.removeEventListener("focus", onFocus);
            window.removeEventListener("beforeunload", onLeaveTab);
            // leaving inside the app with unsaved Setup changes: keep them (saved as a draft of the scenario)
            if (dirty && draft?._key)
                save()
                    .then(() => $U.toast.open({ type: "success", message: $L.l5996 }))
                    .catch(() => {});
        },
        view: () => {
            const wanted = m.route.param("run");
            if (wanted && wanted != routedRun && draft?._key) {
                routedRun = wanted;
                if (run?._key != wanted) loadRun(wanted);
            }
            if (!state.touched) return m(SkeletonRecord);
            const w = ws();
            // a scenario shared with someone who can't open its product: say why instead of "Nothing to see here"
            if (!w && (state.error as any)?.code == 403)
                return (
                    <div class="vp:alert vp:alert-warning vp:m-6 vp:text-sm" data-no-product-access>
                        <i class="vp:i-[hugeicons--square-lock-02]" />
                        <span>{$L.l6456}</span>
                        {/* only people who have DecisionIQ (the top-bar link's permission) get a way back to it */}
                        {$U.auth.can($A.permissions.productOntologyRead, $A.scopes.products) ? (
                            <a class="vp:btn vp:btn-sm" href={$V.routes.list.decisioniq} onclick={(e: Event) => (e.preventDefault(), m.route.set($V.routes.list.decisioniq))}>
                                {$L.l6457}
                            </a>
                        ) : (
                            <a class="vp:btn vp:btn-sm" href="/" onclick={(e: Event) => (e.preventDefault(), m.route.set("/"))}>
                                {$L.l6504}
                            </a>
                        )}
                    </div>
                );
            if (!w) return m(NoData, { state });
            if (attrs.focus) {
                const name = draft?.name ?? (creating ? $L.l4009 : "…");
                return (
                    <div class="ProductDecisions" data-focus>
                        <header data-top>
                            <nav data-crumbs>
                                <button type="button" onclick={() => attrs.onNavigate?.({ back: true })}>
                                    <i class="vp:i-[hugeicons--arrow-left-01]" />
                                    {$L.l3723}
                                </button>
                                <i class="vp:i-[hugeicons--arrow-right-01] vp:opacity-40" />
                                <span>{attrs.title}</span>
                                <i class="vp:i-[hugeicons--arrow-right-01] vp:opacity-40" />
                                <b>{name}</b>
                            </nav>
                            {certificationBar(w)}
                            {w.ontology && (
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-sm"
                                    data-rules-button
                                    onclick={openRules}
                                    title={$L.l3955}
                                >
                                    <i class="vp:i-[hugeicons--shield-key]" />
                                    {$L.l3954}
                                </button>
                            )}
                        </header>
                        {w.service && <div class="vp:alert vp:text-sm vp:alert-error">{w.service}</div>}
                        <main>{draft ? editor(w) : creating ? gallery(w) : m(SkeletonRecord)}</main>
                    </div>
                );
            }
            return (
                <div class="ProductDecisions">
                    <header data-top>
                        <div>
                            <h3>
                                <i
                                    class={attrs.title ? $A.icons.ui.widgetDT : "vp:i-[hugeicons--chart-relationship]"}
                                />
                                {attrs.title ?? $L.l3723}
                            </h3>
                            <p>{$L.l3805}</p>
                        </div>
                        {certificationBar(w)}
                        {w.ontology && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-sm"
                                data-rules-button
                                onclick={openRules}
                                title={$L.l3955}
                            >
                                <i class="vp:i-[hugeicons--shield-key]" />
                                {$L.l3954}
                            </button>
                        )}
                    </header>
                    {w.service && <div class="vp:alert vp:text-sm vp:alert-error">{w.service}</div>}
                    <div data-layout>
                        {sidebar(w)}
                        <main>
                            {draft ? (
                                editor(w)
                            ) : creating || !w.scenarios.length ? (
                                gallery(w)
                            ) : (
                                <p data-empty>{$L.l3806}</p>
                            )}
                        </main>
                    </div>
                </div>
            );
        },
    };
};
