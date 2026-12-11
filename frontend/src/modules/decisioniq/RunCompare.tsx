import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";

/** Solver / engine ids as people write them ("highs" → "HiGHS"); unknown ids pass through */
const PROPER: Record<string, string> = {
    highs: "HiGHS", cbc: "CBC", gurobi: "Gurobi", glpk: "GLPK", scip: "SCIP", ortools: "OR-Tools", "or-tools": "OR-Tools",
    pulp: "PuLP", cplex: "CPLEX", duckdb: "DuckDB", trino: "Trino", spark: "Spark", databricks: "Databricks",
    snowflake: "Snowflake", bigquery: "BigQuery", postgres: "PostgreSQL", postgresql: "PostgreSQL",
};
export const properName = (id?: string | null) => (id ? (PROPER[id.toLowerCase()] ?? id) : "–");

/** A run picked for comparison: its product and key (names come from the run itself). */
export type RunRef = { productId: string; key: string };

type Kpi = { key: string; label: string; baseline?: number; optimized?: number; unit?: string; better: "lower" | "higher" | "neutral"; format: string };
type Param = { name: string; label: string; value: any; unit?: string; source?: string; group?: string };
type Run = {
    _key: string;
    productId: string;
    scenarioKey: string;
    scenarioName: string;
    startedAt: string;
    finishedAt?: string;
    by?: string;
    status: string;
    engine?: string;
    solver?: string;
    bindings?: Array<{ dataset: string; entityName?: string; filters?: Array<{ column: string; op: string; values: Array<string> }> }>;
    result?: {
        kpis?: Array<Kpi>;
        params?: Array<Param>;
        objective?: { baseline: number; optimized: number; unit: string; label: string; sense?: string };
        stats?: { comparison?: Array<{ solver: string; status: string; objective?: number | null; gap?: number | null; seconds?: number; chosen?: boolean }>; [k: string]: any };
    };
};

/** run colours: the first categorical slots of the app palette, so each run keeps its colour in every part of the view */
const COLORS = ["var(--color-primary)", "var(--color-secondary)", "var(--color-accent)", "var(--color-info)"];
const LETTERS = ["A", "B", "C", "D"];

const num = (v: any, digits = 0) =>
    v === null || v === undefined || Number.isNaN(+v) ? "–" : (+v).toLocaleString(undefined, { maximumFractionDigits: digits });
const value = (v: any, format?: string, unit?: string) =>
    v === null || v === undefined
        ? "–"
        : format == "currency" || unit == "$"
          ? (+v).toLocaleString(undefined, { style: "currency", currency: "USD", maximumFractionDigits: 0 })
          : format == "percent"
            ? `${num(v, 1)}%`
            : `${num(v, Math.abs(+v) < 10 ? 1 : 0)}${unit && unit != "$" ? " " + unit : ""}`;
const paramValue = (p?: Param) => (p ? (typeof p.value == "boolean" ? (p.value ? $L.l5716 : $L.l5717) : `${p.value ?? "–"}${p.unit && p.unit != "$" ? " " + p.unit : ""}`) : "–");
const same = (a: any, b: any) => JSON.stringify(a ?? null) == JSON.stringify(b ?? null);

/** The run's Which-rows filters in words ("Flights: flight_date = 2026-09-01"); two runs on different days differ here. */
const rowsOf = (r: Run) =>
    (r.bindings ?? [])
        .filter((b) => b.filters?.length)
        .map(
            (b) =>
                `${b.entityName ?? b.dataset}: ${b
                    .filters!.map((f) =>
                        f.op == "between"
                            ? `${f.column} ${f.values[0]}–${f.values[1]}`
                            : f.op == "in" || f.op == "not_in"
                              ? `${f.column} ${f.op == "in" ? "in" : "not in"} (${f.values.join(", ")})`
                              : `${f.column} ${f.op} ${f.values[0]}`,
                    )
                    .join(" · ")}`,
        )
        .join("; ") || $L.l6455;

/** The solver whose plan was kept (Compare all solvers), or the one the run used. */
const solverOf = (r: Run) => properName(r.result?.stats?.comparison?.find((c) => c.chosen)?.solver ?? r.solver);
const seconds = (r: Run) => (r.finishedAt && r.startedAt ? (new Date(r.finishedAt).getTime() - new Date(r.startedAt).getTime()) / 1000 : null);

/**
 * Runs side by side (DecisionIQ › Runs › Compare): what each plan achieves on every KPI, how far it moved from its own
 * baseline, the change against the first run, and the settings, engine and solver that differ between them.
 */
export const RunCompare: m.ClosureComponent<{ refs: Array<RunRef>; onBack: () => void; onOpen: (r: RunRef & { scenarioKey: string }) => void }> = ({ attrs }) => {
    let runs: Array<Run | null> = attrs.refs.map(() => null),
        error = "";
    Promise.all(
        attrs.refs.map((r) =>
            $U.http.query<any>({ url: `/products/${r.productId}/decisioniq/runs/${r.key}`, method: "GET", background: true } as any).then((x: any) => (x?.data ?? x) as Run),
        ),
    )
        .then((all) => (runs = all))
        .catch((e: any) => (error = e?.response?.message || $L.l104))
        .finally(m.redraw);

    return {
        view: ({ attrs: { onBack, onOpen, refs } }) => {
            const ready = runs.every(Boolean) ? (runs as Array<Run>) : null;
            const head = (
                <header data-compare-head>
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={onBack}>
                        <i class="vp:i-[hugeicons--arrow-left-01]" />
                        {$L.l5700}
                    </button>
                    <div>
                        <h2>{$L.l5701}</h2>
                        <small>{$L.l5702.replace("%n%", String(refs.length))}</small>
                    </div>
                </header>
            );
            if (error) return <section data-run-compare>{[head, <p data-none>{error}</p>]}</section>;
            if (!ready)
                return (
                    <section data-run-compare>
                        {head}
                        <div data-skeleton>
                            {[1, 2, 3].map(() => (
                                <p class="vp:h-24 vp:skeleton vp:rounded-box" />
                            ))}
                        </div>
                    </section>
                );

            // ---- KPI rows: every KPI any run reports, in the first run's order
            const kpiKeys: Array<string> = [];
            ready.forEach((r) => (r.result?.kpis ?? []).forEach((k) => !kpiKeys.includes(k.key) && kpiKeys.push(k.key)));
            const kpiOf = (r: Run, key: string) => r.result?.kpis?.find((k) => k.key == key);

            // ---- settings: only the ones whose value differs between the runs
            const paramNames: Array<string> = [];
            ready.forEach((r) => (r.result?.params ?? []).forEach((p) => !paramNames.includes(p.name) && paramNames.push(p.name)));
            const paramOf = (r: Run, name: string) => r.result?.params?.find((p) => p.name == name);
            const differing = paramNames.filter((n) => ready.some((r) => !same(paramOf(r, n)?.value, paramOf(ready[0], n)?.value)));
            // the solver setting (Compare all solvers, or one solver), not which of equally good plans was kept
            const setup: Array<[string, (r: Run) => string]> = [
                [$L.l5703, (r) => r.engine ?? "–"],
                [$L.l5704, (r) => (r.solver == "compare" ? $L.l5722 : solverOf(r))],
                [$L.l5282, rowsOf],
            ];
            const setupDiff = setup.filter(([, f]) => ready.some((r) => f(r) != f(ready[0])));

            // ---- objective chart: baseline and plan of each run on one scale
            const obj = ready.map((r) => r.result?.objective);
            const max = Math.max(1, ...obj.flatMap((o) => [o?.baseline ?? 0, o?.optimized ?? 0]).map((v) => Math.abs(+v)));
            const objLabel = obj.find(Boolean)?.label ?? $L.l5705;
            const unit = obj.find(Boolean)?.unit;

            return (
                <section data-run-compare>
                    {head}
                    {/* who's who: one card per run, in its colour */}
                    <div data-compare-runs style={`--n:${ready.length}`}>
                        {ready.map((r, i) => {
                            const o = r.result?.objective,
                                pct = o && o.baseline ? ((o.optimized - o.baseline) / Math.abs(o.baseline)) * 100 : null,
                                sec = seconds(r);
                            return (
                                <article data-compare-run style={`--run:${COLORS[i]}`}>
                                    <header>
                                        <span data-letter>{LETTERS[i]}</span>
                                        <a
                                            href="#"
                                            title={$L.l5706}
                                            onclick={(e: Event) => (e.preventDefault(), onOpen({ productId: r.productId, key: r._key, scenarioKey: r.scenarioKey }))}
                                        >
                                            {r.scenarioName}
                                        </a>
                                    </header>
                                    <strong>{value(o?.optimized, "number", o?.unit)}</strong>
                                    {pct !== null && Math.abs(pct) >= 0.05 && (
                                        <em data-good={String((o!.sense ?? "min") == "max" ? pct > 0 : pct < 0)}>
                                            {pct < 0 ? "▼" : "▲"} {Math.abs(pct).toFixed(1)}% {$L.l5707}
                                        </em>
                                    )}
                                    <dl>
                                        <dt>{$L.l5704}</dt>
                                        <dd>{r.solver == "compare" ? `${$L.l5722} · ${$L.l5723} ${solverOf(r)}` : solverOf(r)}</dd>
                                        <dt>{$L.l5703}</dt>
                                        <dd>{r.engine ?? "–"}</dd>
                                        <dt>{$L.l5708}</dt>
                                        <dd>
                                            {new Date(r.startedAt).toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" })}
                                            {sec != null ? ` · ${sec < 60 ? sec.toFixed(1) + " s" : Math.round(sec / 60) + " min"}` : ""}
                                            {r.by ? ` · ${r.by}` : ""}
                                        </dd>
                                    </dl>
                                </article>
                            );
                        })}
                    </div>

                    {/* the objective: each run's plan against its own baseline, one scale */}
                    <figure data-compare-chart>
                        <figcaption>
                            <b>{objLabel}</b>
                            <span>
                                <i data-swatch="baseline" />
                                {$L.l5709}
                                <i data-swatch="plan" />
                                {$L.l5710}
                            </span>
                        </figcaption>
                        {ready.map((r, i) => {
                            const o = r.result?.objective;
                            return (
                                <div data-bar-row style={`--run:${COLORS[i]}`}>
                                    <span data-letter>{LETTERS[i]}</span>
                                    <div data-bars>
                                        <div data-bar="baseline" style={`width:${((Math.abs(o?.baseline ?? 0) / max) * 100).toFixed(2)}%`} title={`${$L.l5709}: ${value(o?.baseline, "number", unit)}`}>
                                            <small>{value(o?.baseline, "number", unit)}</small>
                                        </div>
                                        <div data-bar="plan" style={`width:${((Math.abs(o?.optimized ?? 0) / max) * 100).toFixed(2)}%`} title={`${$L.l5710}: ${value(o?.optimized, "number", unit)}`}>
                                            <small>{value(o?.optimized, "number", unit)}</small>
                                        </div>
                                    </div>
                                </div>
                            );
                        })}
                    </figure>

                    {/* every KPI: the plan's value per run, and the change against run A */}
                    <div data-compare-table role="table" style={`--n:${ready.length}`}>
                        <div role="row" data-head>
                            <span>{$L.l5711}</span>
                            {ready.map((_, i) => (
                                <span style={`--run:${COLORS[i]}`}>
                                    <span data-letter>{LETTERS[i]}</span>
                                </span>
                            ))}
                        </div>
                        {kpiKeys.map((key) => {
                            const first = kpiOf(ready[0], key);
                            return (
                                <div role="row">
                                    <span>{kpiOf(ready.find((r) => kpiOf(r, key))!, key)?.label}</span>
                                    {ready.map((r, i) => {
                                        const k = kpiOf(r, key);
                                        if (!k) return <span>–</span>;
                                        const d = i > 0 && first?.optimized != null && k.optimized != null ? +k.optimized - +first.optimized : null;
                                        const flat = d === null || Math.abs(d) < 1e-6;
                                        const good = flat || k.better == "neutral" ? null : k.better == "lower" ? d! < 0 : d! > 0;
                                        return (
                                            <span title={`${$L.l5709}: ${value(k.baseline, k.format, k.unit)}`}>
                                                <b>{value(k.optimized, k.format, k.unit)}</b>
                                                {i > 0 && (
                                                    <em data-delta={good === null ? "neutral" : good ? "better" : "worse"}>
                                                        {flat ? $L.l5712 : `${d! > 0 ? "+" : "−"}${value(Math.abs(d!), k.format == "percent" ? "number" : k.format, k.format == "percent" ? "pts" : k.unit)} ${$L.l5713}`}
                                                    </em>
                                                )}
                                            </span>
                                        );
                                    })}
                                </div>
                            );
                        })}
                    </div>

                    {/* what was different about the runs */}
                    <div data-compare-settings>
                        <h3>{$L.l5714}</h3>
                        {differing.length == 0 && setupDiff.length == 0 ? (
                            <p>{$L.l5715}</p>
                        ) : (
                            <div data-compare-table role="table" style={`--n:${ready.length}`}>
                                {setupDiff.map(([label, f]) => (
                                    <div role="row">
                                        <span>{label}</span>
                                        {ready.map((r) => (
                                            <span>
                                                <b>{f(r)}</b>
                                            </span>
                                        ))}
                                    </div>
                                ))}
                                {differing.map((n) => (
                                    <div role="row">
                                        <span>{paramOf(ready.find((r) => paramOf(r, n))!, n)?.label ?? n}</span>
                                        {ready.map((r) => (
                                            <span data-changed={String(!same(paramOf(r, n)?.value, paramOf(ready[0], n)?.value))}>
                                                <b>{paramValue(paramOf(r, n))}</b>
                                            </span>
                                        ))}
                                    </div>
                                ))}
                            </div>
                        )}
                    </div>
                </section>
            );
        },
    };
};
