import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";

/** DecisionIQ "Explain this plan": what moves the result, the trade-off between two goals, and why there is no plan. */

type Limit = { id: string; kind: string; label: string; value: number; unit?: string };
type Goal = { name: string; label: string; sense: string; unit?: string };
type Limits = { limits: Array<Limit>; goals: Array<Goal>; targets: number; hardRules: number; unit?: string };
type Item = {
    id: string;
    limitId: string;
    label: string;
    kind: string;
    direction: "up" | "down";
    baseValue: number;
    newValue?: number;
    unit?: string;
    runKey?: string;
    objective?: number;
    effect?: number;
    status: string;
    note?: string;
    solverUsed?: string;
    approximate?: boolean;
};
type Point = {
    index: number;
    weightB: number;
    label: string;
    runKey?: string;
    goalA?: number;
    goalB?: number;
    objective?: number;
    bound?: number;
    status: string;
    duplicate?: boolean;
    approximate?: boolean;
    savedScenarioKey?: string;
};
type Relaxation = {
    index: number;
    type: string;
    text: string;
    cost?: number;
    unit?: string;
    runKey?: string;
    triedScenarioKey?: string;
    triedRunKey?: string;
};
type Job = {
    _key: string;
    kind: "sensitivity" | "tradeoff" | "conflict";
    status: string;
    stopReason?: string;
    approximate: boolean;
    planned: number;
    runsDone: number;
    secondsUsed: number;
    phase?: string;
    error?: string;
    solver?: string;
    objectiveLabel?: string;
    unit?: string;
    scenarioKey: string;
    settings: { stepPct: number; maxRuns: number; maxSeconds: number; goalA?: string; goalB?: string; plans: number };
    reference?: { runKey: string; objective?: number; shownObjective?: number };
    items: Array<Item>;
    points: Array<Point>;
    conflict?: { minimal: boolean; members: Array<{ type: string; text: string }>; relaxations: Array<Relaxation>; note?: string };
};
type Tab = "sensitivity" | "tradeoff" | "conflict";

export type RunExplainAttrs = {
    productId: string | number;
    runKey: string;
    /** optimal | feasible | infeasible … */
    status: string;
    /** the person may run the scenario (start jobs, save, try); everyone who can open the run may read */
    canRun: boolean;
    /** a run an explain job made: it is read, not explained again on its own */
    nested?: boolean;
    onOpenRun: (runKey: string) => void;
    onOpenScenario: (scenarioKey: string, runKey?: string) => void;
};

const q = <T,>(url: string, method: "GET" | "POST" = "GET", body?: object) =>
    $U.http.query<T>({ url, method, body, background: true } as any).then((r: any) => r as T);

const fail = (e: any) => $U.toast.open({ type: "error", message: e?.response?.message || e?.message || $L.l104 });

const num = (v: number | undefined | null, digits = 2) =>
    v == null ? "–" : v.toLocaleString(undefined, { maximumFractionDigits: Math.abs(v) >= 1000 ? 0 : digits });
const withUnit = (v: number | undefined | null, unit?: string) =>
    v == null ? "–" : !unit ? num(v) : /^[$€£¥]$/.test(unit) ? `${unit}${num(v)}` : `${num(v)} ${unit}`;
const signed = (v: number, unit?: string) => `${v > 0 ? "+" : v < 0 ? "−" : ""}${withUnit(Math.abs(v), unit)}`;

const stopText = (j: Job) =>
    j.stopReason == "cap"
        ? $L.l14284.replace("%n%", String(j.settings.maxRuns))
        : j.stopReason == "time"
          ? $L.l14285.replace("%n%", String(j.settings.maxSeconds))
          : j.stopReason == "cancelled"
            ? $L.l14286
            : j.stopReason == "interrupted"
              ? $L.l14320
              : $L.l14323;

export const RunExplain: m.ClosureComponent<RunExplainAttrs> = (vnode) => {
    const infeasible = vnode.attrs.status == "infeasible";
    const solved = vnode.attrs.status == "optimal" || vnode.attrs.status == "feasible";
    let tab: Tab = infeasible ? "conflict" : "sensitivity",
        limits: Limits | null = null,
        jobs: Array<Job> = [],
        job: Job | null = null,
        timer: number | undefined,
        busy = "",
        chosen: Set<string> | null = null,
        step = 10,
        maxRuns = 24,
        maxSeconds = 180,
        goalA = "",
        goalB = "",
        plans = 5,
        picked = -1;

    const stop = () => timer && (clearTimeout(timer), (timer = undefined));
    const poll = (key: string) => {
        stop();
        timer = window.setTimeout(async () => {
            try {
                job = await q<Job>(`/products/${vnode.attrs.productId}/decisioniq/explain/jobs/${key}`);
                if (job.status == "running") poll(key);
                else {
                    jobs = [job, ...jobs.filter((j) => j._key != job!._key)];
                }
            } catch (e) {
                stop();
            }
            m.redraw();
        }, 1200);
    };

    const load = async () => {
        const { productId, runKey } = vnode.attrs;
        stop();
        limits = null;
        job = null;
        jobs = [];
        picked = -1;
        try {
            [limits, jobs] = await Promise.all([
                solved ? q<Limits>(`/products/${productId}/decisioniq/runs/${runKey}/explain/limits`) : Promise.resolve(null),
                q<Array<Job>>(`/products/${productId}/decisioniq/runs/${runKey}/explain/jobs`),
            ]);
            if (limits) {
                chosen = new Set(limits.limits.map((l) => l.id));
                goalA = limits.goals.find((g) => g.sense == "min")?.name ?? limits.goals[0]?.name ?? "";
                goalB = limits.goals.find((g) => g.name != goalA && g.sense == "max")?.name ?? limits.goals.find((g) => g.name != goalA)?.name ?? "";
            }
            show(tab);
            // an infeasible run explains itself when opened (for those who may run it)
            if (infeasible && !job && vnode.attrs.canRun && !vnode.attrs.nested) await start("conflict");
        } catch (e) {
            fail(e);
        }
        m.redraw();
    };

    const show = (t: Tab) => {
        tab = t;
        const j = jobs.find((x) => x.kind == t) ?? null;
        job = j;
        picked = -1;
        if (j?.status == "running") poll(j._key);
        else stop();
    };

    const start = async (kind: Tab) => {
        busy = kind;
        try {
            const body: Record<string, any> = { kind, maxRuns, maxSeconds };
            if (kind == "sensitivity") Object.assign(body, { stepPct: step, limits: [...(chosen ?? [])] });
            if (kind == "tradeoff") Object.assign(body, { goalA, goalB, plans });
            if (kind == "conflict") Object.assign(body, { maxRuns: Math.max(maxRuns, 30) });
            job = await q<Job>(`/products/${vnode.attrs.productId}/decisioniq/runs/${vnode.attrs.runKey}/explain/jobs`, "POST", body);
            jobs = [job, ...jobs];
            poll(job._key);
        } catch (e) {
            fail(e);
        }
        busy = "";
        m.redraw();
    };

    const cancel = async () => {
        if (!job) return;
        busy = "cancel";
        try {
            await q(`/products/${vnode.attrs.productId}/decisioniq/explain/jobs/${job._key}/cancel`, "POST");
        } catch (e) {
            fail(e);
        }
        busy = "";
        m.redraw();
    };

    const approx = (j: Job) =>
        j.approximate && (
            <span class="vp:badge vp:badge-warning" data-approximate title={stopText(j)}>
                <i class="vp:i-[hugeicons--alert-02]" />
                {$L.l14283}
            </span>
        );

    const progress = (j: Job) =>
        j.status == "running" && (
            <div data-explain-progress role="status" aria-live="polite">
                <progress class="vp:progress vp:progress-primary" aria-label={$L.l14325} value={j.runsDone} max={Math.max(1, j.planned)} />
                <span data-progress-text>
                    {$L.l14282
                        .replace("%done%", String(j.runsDone))
                        .replace("%planned%", String(j.planned))
                        .replace("%secs%", String(Math.round(j.secondsUsed)))
                        .replace("%max%", String(j.settings.maxSeconds))}
                </span>
                {j.phase && <small>{j.phase}</small>}
                <button type="button" class="vp:btn vp:btn-sm" data-explain-cancel disabled={busy == "cancel"} onclick={cancel}>
                    {$L.l14281}
                </button>
            </div>
        );

    const caps = () => (
        <details data-explain-caps>
            <summary>{$L.l14277}</summary>
            <label>
                <span>{$L.l14278}</span>
                <input type="number" class="vp:input vp:input-sm" min="1" max="60" value={maxRuns} data-explain-max-runs oninput={(e: Event) => (maxRuns = Number((e.target as HTMLInputElement).value) || 1)} />
            </label>
            <label>
                <span>{$L.l14279}</span>
                <input type="number" class="vp:input vp:input-sm" min="5" max="900" value={maxSeconds} data-explain-max-seconds oninput={(e: Event) => (maxSeconds = Number((e.target as HTMLInputElement).value) || 5)} />
            </label>
        </details>
    );

    const jobHead = (j: Job) => (
        <div data-explain-head>
            {approx(j)}
            {j.solver && <small>{$L.l14319.replace("%solver%", j.solver == "compare" ? "all solvers (compare)" : j.solver)}</small>}
            <small data-runs-used>
                {j.runsDone} / {j.planned}
            </small>
        </div>
    );

    // ---- what moves the result
    const sensitivity = () => {
        const j = job;
        const running = j?.status == "running";
        const done = (j?.items ?? []).filter((i) => i.status == "done" && i.effect != null);
        const max = Math.max(1e-9, ...done.map((i) => Math.abs(i.effect!)));
        const ranked = [...(j?.items ?? [])]
            .filter((i) => i.status != "pending" && i.status != "skipped")
            .sort((a, b) => Math.abs(b.effect ?? -1) - Math.abs(a.effect ?? -1));
        return (
            <div data-explain-pane="sensitivity">
                <p>{$L.l14274}</p>
                {!running && (
                    <form
                        data-explain-form
                        onsubmit={(e: Event) => (e.preventDefault(), start("sensitivity"))}
                    >
                        <label>
                            <span>{$L.l14275}</span>
                            <input type="number" class="vp:input vp:input-sm" min="0.1" max="100" step="any" value={step} data-explain-step oninput={(e: Event) => (step = Number((e.target as HTMLInputElement).value) || 10)} />
                        </label>
                        <fieldset>
                            <legend>{$L.l14276}</legend>
                            {(limits?.limits ?? []).map((l) => (
                                <label data-limit={l.id}>
                                    <input
                                        type="checkbox"
                                        class="vp:checkbox vp:checkbox-sm"
                                        checked={chosen?.has(l.id)}
                                        onchange={(e: Event) => ((e.target as HTMLInputElement).checked ? chosen!.add(l.id) : chosen!.delete(l.id))}
                                    />
                                    <span>{l.label}</span>
                                    <small>{withUnit(l.value, l.unit)}</small>
                                </label>
                            ))}
                        </fieldset>
                        {caps()}
                        <button type="submit" class="vp:btn vp:btn-primary vp:btn-sm" data-explain-start disabled={busy != "" || !chosen?.size}>
                            <i class="vp:i-[hugeicons--play]" />
                            {$L.l14280}
                        </button>
                    </form>
                )}
                {j && progress(j)}
                {j && j.status != "running" && jobHead(j)}
                {j?.error && <div class="vp:alert vp:alert-warning vp:text-sm">{j.error}</div>}
                {j && done.length + ranked.length > 0 && (
                    <section data-explain-chart aria-label={$L.l14287.replace("%label%", j.objectiveLabel ?? "").replace("%unit%", j.unit ?? "")}>
                        <h5>{$L.l14287.replace("%label%", j.objectiveLabel ?? "").replace("%unit%", j.unit ?? "")}</h5>
                        {j.reference && (
                            <p>
                                <button type="button" class="vp:link" data-open-reference onclick={() => vnode.attrs.onOpenRun(j.reference!.runKey)}>
                                    {$L.l14288}: {withUnit(j.reference.objective, j.unit)}
                                </button>
                                <small> · {$L.l14289}</small>
                            </p>
                        )}
                        <ol data-bars>
                            {ranked.map((i) => (
                                <li data-explain-bar data-direction={i.direction} data-status={i.status} data-effect={i.effect ?? ""} data-run={i.runKey}>
                                    <button type="button" disabled={!i.runKey} title={$L.l14316} onclick={() => i.runKey && vnode.attrs.onOpenRun(i.runKey)}>
                                        <span data-bar-label>
                                            <i class={i.direction == "up" ? "vp:i-[hugeicons--arrow-up-02]" : "vp:i-[hugeicons--arrow-down-02]"} aria-label={i.direction == "up" ? $L.l14317 : $L.l14318} />
                                            {i.label} {i.direction == "up" ? "+" : "−"}
                                            {j.settings.stepPct}%
                                            <small>
                                                {" "}
                                                {withUnit(i.baseValue, i.unit)} → {withUnit(i.newValue, i.unit)}
                                            </small>
                                        </span>
                                        <span data-bar-track>
                                            {i.effect != null ? (
                                                <span data-bar-fill data-sign={i.effect < 0 ? "down" : "up"} style={`width:${Math.max(2, (Math.abs(i.effect) / max) * 100)}%`} />
                                            ) : null}
                                        </span>
                                        <b data-bar-value>{i.effect != null ? signed(i.effect, j.unit) : $L.l14290}</b>
                                    </button>
                                </li>
                            ))}
                        </ol>
                        {(j.items ?? []).filter((i) => i.status == "skipped").map((i) => (
                            <small data-skipped>
                                {i.label} {i.direction == "up" ? "+" : "−"}: {$L.l14291.replace("%why%", i.note ?? "")}{" "}
                            </small>
                        ))}
                    </section>
                )}
            </div>
        );
    };

    // ---- trade-off
    const tradeoff = () => {
        const j = job;
        const running = j?.status == "running";
        const gA = limits?.goals.find((g) => g.name == (j?.settings.goalA ?? goalA));
        const gB = limits?.goals.find((g) => g.name == (j?.settings.goalB ?? goalB));
        const drawn = (j?.points ?? []).filter((p) => p.status == "done" && !p.duplicate && p.goalA != null && p.goalB != null);
        const W = 520, H = 280, P = 46;
        const xs = drawn.map((p) => p.goalA!), ys = drawn.map((p) => p.goalB!);
        const [x0, x1] = [Math.min(...xs), Math.max(...xs)];
        const [y0, y1] = [Math.min(...ys), Math.max(...ys)];
        const sx = (v: number) => P + (x1 == x0 ? (W - 2 * P) / 2 : ((v - x0) / (x1 - x0)) * (W - 2 * P));
        const sy = (v: number) => H - P - (y1 == y0 ? (H - 2 * P) / 2 : ((v - y0) / (y1 - y0)) * (H - 2 * P));
        const sel = j?.points.find((p) => p.index == picked);
        const wText = (p: Point) =>
            $L.l14322
                .replace("%a%", gA?.label ?? "")
                .replace("%wa%", String(Math.round((1 - p.weightB) * 100)))
                .replace("%b%", gB?.label ?? "")
                .replace("%wb%", String(Math.round(p.weightB * 100)));
        const save = async (p: Point) => {
            busy = "save";
            try {
                const r = await q<{ scenarioKey: string; scenarioName: string; runKey?: string }>(
                    `/products/${vnode.attrs.productId}/decisioniq/explain/jobs/${j!._key}/points/${p.index}/save`,
                    "POST",
                );
                p.savedScenarioKey = r.scenarioKey;
                (p as any).savedRunKey = r.runKey;
                $U.toast.open({ type: "success", message: r.scenarioName });
            } catch (e) {
                fail(e);
            }
            busy = "";
            m.redraw();
        };
        return (
            <div data-explain-pane="tradeoff">
                {!running && (
                    <form data-explain-form onsubmit={(e: Event) => (e.preventDefault(), goalA == goalB ? $U.toast.open({ type: "error", message: $L.l14315 }) : start("tradeoff"))}>
                        <label>
                            <span>{$L.l14292}</span>
                            <select class="vp:select vp:select-sm" data-goal-a value={goalA} onchange={(e: Event) => (goalA = (e.target as HTMLSelectElement).value)}>
                                {(limits?.goals ?? []).map((g) => (
                                    <option value={g.name} selected={g.name == goalA}>
                                        {g.label}
                                    </option>
                                ))}
                            </select>
                        </label>
                        <label>
                            <span>{$L.l14293}</span>
                            <select class="vp:select vp:select-sm" data-goal-b value={goalB} onchange={(e: Event) => (goalB = (e.target as HTMLSelectElement).value)}>
                                {(limits?.goals ?? []).map((g) => (
                                    <option value={g.name} selected={g.name == goalB}>
                                        {g.label}
                                    </option>
                                ))}
                            </select>
                        </label>
                        <label>
                            <span>{$L.l14294}</span>
                            <input type="number" class="vp:input vp:input-sm" min="2" max="9" value={plans} data-explain-plans oninput={(e: Event) => (plans = Number((e.target as HTMLInputElement).value) || 5)} />
                        </label>
                        {caps()}
                        <button type="submit" class="vp:btn vp:btn-primary vp:btn-sm" data-explain-start disabled={busy != "" || !goalA || !goalB}>
                            <i class="vp:i-[hugeicons--play]" />
                            {$L.l14280}
                        </button>
                    </form>
                )}
                {j && progress(j)}
                {j && j.status != "running" && jobHead(j)}
                {j?.error && <div class="vp:alert vp:alert-warning vp:text-sm">{j.error}</div>}
                {j && drawn.length > 0 && (
                    <section data-explain-curve>
                        <h5>
                            {$L.l14295}: {gA?.label} / {gB?.label}
                        </h5>
                        {drawn.length < j.settings.plans && <small data-fewer>{$L.l14298.replace("%n%", String(drawn.length)).replace("%m%", String(j.settings.plans))}</small>}
                        {j.status != "running" && drawn.length == 1 && <p data-no-tradeoff>{$L.l14324}</p>}
                        <svg viewBox={`0 0 ${W} ${H}`} role="group" aria-label={`${gA?.label} / ${gB?.label}`}>
                            <line x1={P} y1={H - P} x2={W - P / 2} y2={H - P} stroke="currentColor" opacity="0.3" />
                            <line x1={P} y1={P / 2} x2={P} y2={H - P} stroke="currentColor" opacity="0.3" />
                            <polyline fill="none" stroke="currentColor" stroke-width="2" opacity="0.5" points={[...drawn].sort((a, b) => a.goalA! - b.goalA!).map((p) => `${sx(p.goalA!)},${sy(p.goalB!)}`).join(" ")} />
                            {drawn.map((p) => (
                                <g data-point={p.index} data-selected={picked == p.index ? "true" : "false"} tabindex="0" role="button" aria-label={$L.l14314.replace("%n%", String(p.index + 1)).replace("%a%", gA?.label ?? "").replace("%av%", withUnit(p.goalA, gA?.unit)).replace("%b%", gB?.label ?? "").replace("%bv%", withUnit(p.goalB, gB?.unit))} onclick={() => (picked = p.index)} onkeydown={(e: KeyboardEvent) => (e.key == "Enter" || e.key == " ") && (picked = p.index)}>
                                    <circle cx={sx(p.goalA!)} cy={sy(p.goalB!)} r={picked == p.index ? 9 : 7} fill={picked == p.index ? "var(--color-primary)" : "var(--color-base-100)"} stroke="var(--color-primary)" stroke-width="2" />
                                    <text x={sx(p.goalA!)} y={sy(p.goalB!) - 12} text-anchor="middle" font-size="11" fill="currentColor">
                                        {p.index + 1}
                                    </text>
                                </g>
                            ))}
                            <text x={W / 2} y={H - 8} text-anchor="middle" font-size="11" fill="currentColor">
                                {gA?.label}
                                {gA?.unit ? ` (${gA.unit})` : ""}
                            </text>
                            <text x={12} y={H / 2} text-anchor="middle" font-size="11" fill="currentColor" transform={`rotate(-90 12 ${H / 2})`}>
                                {gB?.label}
                                {gB?.unit ? ` (${gB.unit})` : ""}
                            </text>
                        </svg>
                        <table data-explain-points>
                            <thead>
                                <tr>
                                    <th>#</th>
                                    <th>{gA?.label}</th>
                                    <th>{gB?.label}</th>
                                    <th />
                                </tr>
                            </thead>
                            <tbody>
                                {j.points.filter((p) => p.status == "done" && !p.duplicate).map((p) => (
                                    <tr data-point-row={p.index} data-selected={picked == p.index ? "true" : "false"}>
                                        <td>
                                            <button type="button" class="vp:link" onclick={() => (picked = p.index)}>
                                                {p.index + 1}
                                            </button>
                                        </td>
                                        <td data-goal-a-value>{withUnit(p.goalA, gA?.unit)}</td>
                                        <td data-goal-b-value>{withUnit(p.goalB, gB?.unit)}</td>
                                        <td>
                                            {p.runKey && (
                                                <button type="button" class="vp:btn vp:btn-xs" onclick={() => vnode.attrs.onOpenRun(p.runKey!)}>
                                                    {$L.l14316}
                                                </button>
                                            )}
                                        </td>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                        <div data-explain-selected>
                            {sel && sel.status == "done" ? (
                                <div>
                                    <b>{sel.label}</b> {j.approximate && <span class="vp:badge vp:badge-warning">{$L.l14283}</span>}
                                    <p data-selected-values>
                                        {gA?.label}: <b>{withUnit(sel.goalA, gA?.unit)}</b> · {gB?.label}: <b>{withUnit(sel.goalB, gB?.unit)}</b>
                                    </p>
                                    <small>{wText(sel)}</small>
                                    <div>
                                        {sel.savedScenarioKey ? (
                                            <button type="button" class="vp:btn vp:btn-sm" data-open-saved onclick={() => vnode.attrs.onOpenScenario(sel.savedScenarioKey!, (sel as any).savedRunKey)}>
                                                {$L.l14297}
                                            </button>
                                        ) : (
                                            <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" data-save-point disabled={busy == "save"} onclick={() => save(sel)}>
                                                <i class="vp:i-[hugeicons--floppy-disk]" />
                                                {$L.l14296}
                                            </button>
                                        )}
                                    </div>
                                </div>
                            ) : (
                                <small>{$L.l14299}</small>
                            )}
                        </div>
                    </section>
                )}
            </div>
        );
    };

    // ---- why no plan
    const conflict = () => {
        const { canRun } = vnode.attrs;
        const j = job;
        const c = j?.conflict;
        const tryIt = async (r: Relaxation) => {
            busy = "try" + r.index;
            try {
                const res = await q<{ scenarioKey: string; scenarioName: string; runKey?: string }>(
                    `/products/${vnode.attrs.productId}/decisioniq/explain/jobs/${j!._key}/relaxations/${r.index}/try`,
                    "POST",
                );
                r.triedScenarioKey = res.scenarioKey;
                r.triedRunKey = res.runKey;
                $U.toast.open({ type: "success", message: res.scenarioName });
            } catch (e) {
                fail(e);
            }
            busy = "";
            m.redraw();
        };
        return (
            <div data-explain-pane="conflict">
                {!j && !canRun && <div class="vp:alert vp:text-sm">{$L.l14308}</div>}
                {!j && canRun && busy == "" && (
                    <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" data-explain-start onclick={() => start("conflict")}>
                        <i class="vp:i-[hugeicons--play]" />
                        {$L.l14280}
                    </button>
                )}
                {j && progress(j)}
                {j && j.status == "running" && <small>{$L.l14307}</small>}
                {j && j.status != "running" && jobHead(j)}
                {j?.error && <div class="vp:alert vp:alert-warning vp:text-sm">{j.error}</div>}
                {c && (
                    <section data-conflict-members>
                        <h5>{$L.l14300}</h5>
                        {c.members.length > 0 && <p>{$L.l14301}</p>}
                        {c.note && <p>{c.note}</p>}
                        {!c.minimal && <p data-not-minimal>{$L.l14309}</p>}
                        <ul>
                            {c.members.map((mem) => (
                                <li data-conflict-member data-type={mem.type}>
                                    {mem.text}
                                </li>
                            ))}
                        </ul>
                    </section>
                )}
                {c && c.relaxations.length > 0 && (
                    <section data-relaxations>
                        <h5>{$L.l14302}</h5>
                        <ul>
                            {c.relaxations.map((r) => (
                                <li data-relaxation={r.index}>
                                    <div>
                                        <b>{r.text}</b>
                                        <small data-cost>
                                            {$L.l14303}: <b>{withUnit(r.cost, r.unit)}</b>
                                        </small>
                                    </div>
                                    {r.triedScenarioKey ? (
                                        <button type="button" class="vp:btn vp:btn-sm" data-open-copy onclick={() => vnode.attrs.onOpenScenario(r.triedScenarioKey!, r.triedRunKey)}>
                                            {$L.l14305}
                                        </button>
                                    ) : (
                                        <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" data-try-this title={$L.l14306} disabled={busy == "try" + r.index} onclick={() => tryIt(r)}>
                                            {$L.l14304}
                                        </button>
                                    )}
                                </li>
                            ))}
                        </ul>
                    </section>
                )}
            </div>
        );
    };

    return {
        oninit: () => {
            void load();
        },
        onremove: stop,
        view: ({ attrs }) => {
            if (!solved && !infeasible) return null;
            const tabs: Array<[Tab, string]> = infeasible
                ? [["conflict", $L.l14273]]
                : [
                      ["sensitivity", $L.l14271],
                      ["tradeoff", $L.l14272],
                  ];
            return (
                <section data-explain>
                    <header>
                        <h4>{$L.l14270}</h4>
                        {!attrs.canRun && <small>{$L.l14308}</small>}
                    </header>
                    <div role="tablist" class="vp:tabs-border vp:tabs">
                        {tabs.map(([t, label]) => (
                            <button type="button" role="tab" aria-selected={tab == t ? "true" : "false"} data-explain-tab={t} class={`vp:tab ${tab == t ? "vp:tab-active" : ""}`} onclick={() => (show(t), m.redraw())}>
                                {label}
                            </button>
                        ))}
                    </div>
                    {tab == "sensitivity" ? sensitivity() : tab == "tradeoff" ? tradeoff() : conflict()}
                </section>
            );
        },
    };
};
