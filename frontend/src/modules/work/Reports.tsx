import m from "mithril";
import { api, shortDay } from "./cards";
import { loadSprints } from "./Sprints";
import type { Item, Sprint, SprintBoard } from "./model";

/** Burndown and velocity of a project that plans sprints. Every figure has a data table and every point opens its items. */

type Who = { id: string; name: string; kind: string } | null;
type Card = { id: string; key: string; title: string; type: string; assignee: Who };
type Ref = { id: string; points: number | null; status?: string };
type Day = {
    n: number;
    date: string;
    hasLine: boolean;
    remaining: number | null;
    ideal: number;
    addedPoints: number;
    removedPoints: number;
    completedPoints: number;
    remainingItems: Ref[];
    added: Ref[];
    removed: Ref[];
    completed: Ref[];
};
type Burndown = {
    state: string;
    final?: boolean;
    unavailable?: boolean;
    sprint: { id: string; name: string; startDate: string; endDate: string };
    planned?: { items: number; points: number; notEstimated: number };
    startScope?: number;
    notEstimated?: number;
    itemsNow?: number;
    today?: number | null;
    dayCount?: number;
    hidden?: number;
    days?: Day[];
    items?: Record<string, Card>;
};
type VRow = {
    sprint: { id: string; name: string; startDate: string; endDate: string };
    unavailable?: boolean;
    committed: number;
    completed: number;
    addedPoints: number;
    removedPoints: number;
    addedItems: number;
    removedItems: number;
    agentShare: number;
    notEstimated: number;
    committedItems: Ref[];
    completedItems: Ref[];
};
type Velocity = { sprints: VRow[]; completedSprints: number; shown: number; average: number | null; averageOf: number; hidden: number; items: Record<string, Card> };
type Drill = { title: string; refs: Ref[]; total: number; cards: Record<string, Card> };

const TABS = ["burndown", "velocity"] as const;
type Tab = (typeof TABS)[number];

const plural = (n: number, one: string, many = `${one}s`) => `${n} ${n === 1 ? one : many}`;
const pts = (n: number) => plural(n, "point");

const agentMark = (who: Who) =>
    who?.kind === "agent" ? (
        <span data-agent-badge data-agent-word>
            <i class="vp:i-[solar--cpu-bolt-linear]" aria-hidden="true" /> Agent
        </span>
    ) : null;

/** The side list of exactly the items behind a figure; its total equals the figure clicked. */
const drillPanel = (d: Drill, close: () => void, open: (key: string) => void) => (
    <aside data-drilldown role="region" aria-label={d.title} tabindex="-1" oncreate={(v: m.VnodeDOM) => (v.dom as HTMLElement).focus()}>
        <header>
            <h3>{d.title}</h3>
            <button type="button" class="vp:btn vp:btn-sm" data-drill-close onclick={close}>
                Close
            </button>
        </header>
        <p data-drill-total>
            <b>
                {plural(d.refs.length, "item")}, {pts(d.total)}
            </b>
        </p>
        {d.refs.length === 0 ? (
            <p data-muted>No items.</p>
        ) : (
            <ul>
                {d.refs.map((r) => {
                    const c = d.cards[r.id];
                    return (
                        <li data-drill-item={c?.key}>
                            <button type="button" class="vp:link" data-link onclick={() => c && open(c.key)}>
                                {c?.key ?? r.id}
                            </button>{" "}
                            {c?.title} · {r.points == null ? "not estimated" : pts(r.points)}
                            {r.status ? ` · ${r.status}` : ""} · {c?.assignee ? c.assignee.name : "Unassigned"} {agentMark(c?.assignee ?? null)}
                        </li>
                    );
                })}
            </ul>
        )}
    </aside>
);

const sum = (refs: Ref[]) => refs.reduce((t, r) => t + (r.points ?? 0), 0);

// ------------------------------------------------------------------ the burndown chart

const W = 640,
    H = 300,
    L = 44,
    R = 16,
    T = 24,
    B = 40;

const burndownChart = (b: Burndown, pick: (kind: string, day: Day) => void) => {
    const days = b.days ?? [];
    const top = Math.max(1, b.startScope ?? 0, ...days.map((d) => d.remaining ?? 0));
    const x = (i: number) => L + (days.length <= 1 ? (W - L - R) / 2 : (i * (W - L - R)) / (days.length - 1));
    const y = (v: number) => T + (1 - v / top) * (H - T - B);
    const line = days.filter((d) => d.hasLine);
    const marks = days.flatMap((d, i) => [
        ...(d.addedPoints || d.added.length ? [{ d, i, kind: "added", up: true }] : []),
        ...(d.removedPoints || d.removed.length ? [{ d, i, kind: "removed", up: false }] : []),
    ]);
    return (
        <div data-chart-frame style="overflow-x:auto">
            <svg data-burndown-chart viewBox={`0 0 ${W} ${H}`} width={W} height={H} role="group" aria-label={`Burndown of ${b.sprint.name}: remaining points per day against the ideal line. The data table below has every figure.`} style="max-width:none">
                <line x1={L} y1={y(0)} x2={W - R} y2={y(0)} stroke="currentColor" stroke-opacity=".4" />
                <line x1={L} y1={T} x2={L} y2={y(0)} stroke="currentColor" stroke-opacity=".4" />
                {[0, 0.5, 1].map((f) => (
                    <text x={L - 6} y={y(top * f) + 4} text-anchor="end" font-size="11" fill="currentColor">
                        {Math.round(top * f)}
                    </text>
                ))}
                {days.map((d, i) => (
                    <text x={x(i)} y={H - 22} text-anchor="middle" font-size="11" fill="currentColor">
                        {days.length > 14 && i % 2 ? "" : d.n}
                    </text>
                ))}
                <text x={(W + L) / 2} y={H - 6} text-anchor="middle" font-size="11" fill="currentColor">
                    Day of sprint
                </text>
                <polyline data-ideal-line fill="none" stroke="currentColor" stroke-width="2" stroke-dasharray="6 5" stroke-opacity=".7" points={days.map((d, i) => `${x(i)},${y(d.ideal)}`).join(" ")} />
                {b.today != null && (
                    <g data-today-mark>
                        <line x1={x(b.today - 1)} y1={T} x2={x(b.today - 1)} y2={y(0)} stroke="currentColor" stroke-dasharray="2 3" stroke-opacity=".6" />
                        <text x={x(b.today - 1)} y={T - 8} text-anchor="middle" font-size="11" fill="currentColor">
                            Today
                        </text>
                    </g>
                )}
                {line.length > 1 && <polyline data-remaining-line fill="none" stroke="currentColor" stroke-width="3" points={line.map((d) => `${x(d.n - 1)},${y(d.remaining ?? 0)}`).join(" ")} />}
                {line.map((d) => (
                    <circle
                        data-point={d.n}
                        cx={x(d.n - 1)}
                        cy={y(d.remaining ?? 0)}
                        r="6"
                        fill="Canvas"
                        stroke="currentColor"
                        stroke-width="3"
                        tabindex="0"
                        role="button"
                        aria-label={`Day ${d.n}, ${d.date}: ${pts(d.remaining ?? 0)} remaining, ideal ${d.ideal}. Open the items.`}
                        style="cursor:pointer"
                        onclick={() => pick("remaining", d)}
                        onkeydown={(e: KeyboardEvent) => void ((e.key === "Enter" || e.key === " ") && (e.preventDefault(), pick("remaining", d)))}
                    />
                ))}
                {marks.map(({ d, i, kind, up }) => {
                    const cy = y(d.remaining ?? d.ideal) + (up ? -16 : 16);
                    const cx = x(i);
                    return (
                        <g
                            data-scope-mark={kind}
                            data-day={d.n}
                            tabindex="0"
                            role="button"
                            aria-label={`Day ${d.n}: ${kind === "added" ? `${pts(d.addedPoints)} added` : `${pts(d.removedPoints)} removed`}. Open the items.`}
                            style="cursor:pointer"
                            onclick={() => pick(kind, d)}
                            onkeydown={(e: KeyboardEvent) => void ((e.key === "Enter" || e.key === " ") && (e.preventDefault(), pick(kind, d)))}
                        >
                            <path d={up ? `M${cx},${cy - 7} l7,13 h-14 z` : `M${cx},${cy + 7} l7,-13 h-14 z`} fill="currentColor" />
                            <text x={cx} y={up ? cy - 11 : cy + 20} text-anchor="middle" font-size="11" fill="currentColor">
                                {kind === "added" ? `+${d.addedPoints}` : `-${d.removedPoints}`}
                            </text>
                        </g>
                    );
                })}
            </svg>
        </div>
    );
};

export const ReportView: m.ClosureComponent<{ projectId: string; onopen: (i: Item) => void }> = (initial) => {
    let board: SprintBoard | null = null,
        tab: Tab = "burndown",
        sprintId = "",
        burndown: Burndown | null = null,
        velocity: Velocity | null = null,
        drill: Drill | null = null,
        error = "",
        loadedFor = "",
        tableOpen = true;
    const project = () => initial.attrs.projectId;
    const fail = (e: any) => (error = e?.response?.message || "Something went wrong. Try again.");
    const open = (key: string) => initial.attrs.onopen({ key } as Item);

    const pickSprint = (list: Sprint[]) => list.find((s) => s.state === "Active") ?? list.find((s) => s.state === "Completed") ?? list[0];
    const loadBurndown = async () => {
        burndown = null;
        drill = null;
        if (!sprintId) return;
        try {
            burndown = await api<Burndown>(`/work-tracker/sprints/${sprintId}/burndown`);
            error = "";
        } catch (e) {
            fail(e);
        }
        m.redraw();
    };
    const loadVelocity = async () => {
        drill = null;
        try {
            velocity = await api<Velocity>(`/work-tracker/projects/${project()}/velocity`);
            error = "";
        } catch (e) {
            fail(e);
        }
        m.redraw();
    };
    const start = async () => {
        const id = project();
        loadedFor = id;
        board = null;
        burndown = velocity = null;
        try {
            const b = await loadSprints(id);
            if (id !== project()) return;
            board = b;
            sprintId = pickSprint(b.sprints)?.id ?? "";
            await Promise.all([loadBurndown(), loadVelocity()]);
        } catch (e) {
            fail(e);
        }
        m.redraw();
    };
    const showBurn = (kind: string, d: Day) => {
        if (!burndown?.items) return;
        const refs = kind === "remaining" ? d.remainingItems : kind === "added" ? d.added : kind === "removed" ? d.removed : d.completed;
        const label = { remaining: "Remaining", added: "Added", removed: "Removed", completed: "Completed" }[kind];
        drill = { title: `${label} on day ${d.n} (${shortDay(d.date)})`, refs, total: sum(refs), cards: burndown.items };
    };
    const showVelocity = (r: VRow, kind: "committed" | "completed") => {
        if (!velocity) return;
        const refs = kind === "committed" ? r.committedItems : r.completedItems;
        drill = { title: `${kind === "committed" ? "Committed" : "Completed"} in ${r.sprint.name}`, refs, total: sum(refs), cards: velocity.items };
    };

    // ---------------------------------------------------------------- burndown
    const burndownView = () => {
        const b = burndown;
        if (!b) return <p class="vp:h-24 vp:skeleton" />;
        if (b.state === "Planned")
            return (
                <div data-report-state="planned">
                    <p>This sprint has not started. The burndown begins on {shortDay(b.sprint.startDate)}.</p>
                    <p data-muted>
                        Planned scope: {plural(b.planned?.items ?? 0, "item")}, {pts(b.planned?.points ?? 0)}
                        {b.planned?.notEstimated ? `, ${b.planned.notEstimated} not estimated` : ""}.
                    </p>
                </div>
            );
        if (b.unavailable) return <p data-report-state="unavailable" data-muted>History for this sprint is not available, so there is no burndown to show.</p>;
        const days = b.days ?? [];
        const lined = days.filter((d) => d.hasLine);
        const noPoints = (b.startScope ?? 0) === 0 && days.every((d) => (d.remaining ?? 0) === 0 && !d.addedPoints && !d.completedPoints);
        const changes = days.flatMap((d) => [
            ...d.added.map((r) => ({ d, r, sign: "+", word: "added" })),
            ...d.removed.map((r) => ({ d, r, sign: "-", word: "removed" })),
        ]);
        return (
            <div data-burndown>
                <p data-report-head>
                    <b>{b.sprint.name}</b> · {shortDay(b.sprint.startDate)} to {shortDay(b.sprint.endDate)}
                    {b.final && <span data-chip data-final> Final</span>}
                </p>
                {b.hidden ? (
                    <p data-muted data-hidden-note>
                        Figures count the items you can see; {plural(b.hidden, "item")} {b.hidden === 1 ? "is" : "are"} hidden from you.
                    </p>
                ) : null}
                {noPoints ? (
                    <p data-report-state="no-points">
                        No story points on this sprint's items, so there is nothing to burn down. Add points in the Backlog. ({plural(b.itemsNow ?? 0, "item")} in the sprint.)
                    </p>
                ) : (
                    [
                        lined.length === 1 && b.state === "Active" && (
                            <p data-report-state="first-day">
                                Day {lined[0].n} of {b.dayCount}. The line fills in as days pass.
                            </p>
                        ),
                        burndownChart(b, showBurn),
                        <ul data-legend aria-label="Legend">
                            <li>Remaining: solid line with round markers</li>
                            <li>Ideal: dashed line from {pts(b.startScope ?? 0)} to 0 on the last day</li>
                            <li>▲ points added after the start · ▼ points removed after the start</li>
                            {b.today != null && <li>Today is marked; days after today have no line.</li>}
                        </ul>,
                        changes.length > 0 && (
                            <ul data-scope-changes aria-label="Scope changes">
                                {changes.map(({ d, r, sign, word }) => (
                                    <li>
                                        {sign}
                                        {r.points ?? 0} points {word}: {b.items?.[r.id]?.key ?? r.id} (day {d.n})
                                    </li>
                                ))}
                            </ul>
                        ),
                    ]
                )}
                {(b.notEstimated ?? 0) > 0 && (
                    <p data-muted data-not-estimated>
                        {plural(b.notEstimated!, "item")} not estimated
                    </p>
                )}
                <p>
                    <button type="button" class="vp:btn vp:btn-sm" aria-expanded={tableOpen ? "true" : "false"} data-table-toggle onclick={() => (tableOpen = !tableOpen)}>
                        {tableOpen ? "Hide data table" : "Show data table"}
                    </button>
                </p>
                <div data-data-table style={tableOpen ? "" : "position:absolute;left:-9999px"}>
                    <table data-burndown-table aria-label={`Burndown data of ${b.sprint.name}`}>
                        <thead>
                            <tr>
                                {["Day", "Remaining", "Ideal", "Added", "Removed", "Completed"].map((h) => (
                                    <th scope="col">{h}</th>
                                ))}
                            </tr>
                        </thead>
                        <tbody>
                            {days.map((d) => {
                                const cell = (kind: string, value: number | null, count: number) =>
                                    d.hasLine && (value !== null) ? (
                                        <td>
                                            <button type="button" class="vp:link" data-cell={kind} data-day={d.n} onclick={() => showBurn(kind, d)}>
                                                {value}
                                            </button>
                                        </td>
                                    ) : (
                                        <td>{d.hasLine ? count : "–"}</td>
                                    );
                                return (
                                    <tr data-day-row={d.n}>
                                        <th scope="row">
                                            {d.n} · {shortDay(d.date)}
                                        </th>
                                        {cell("remaining", d.remaining, 0)}
                                        <td>{d.ideal}</td>
                                        {cell("added", d.hasLine ? d.addedPoints : null, 0)}
                                        {cell("removed", d.hasLine ? d.removedPoints : null, 0)}
                                        {cell("completed", d.hasLine ? d.completedPoints : null, 0)}
                                    </tr>
                                );
                            })}
                        </tbody>
                    </table>
                </div>
            </div>
        );
    };

    // ---------------------------------------------------------------- velocity
    const velocityChart = (v: Velocity) => {
        const rows = v.sprints.filter((r) => !r.unavailable);
        const top = Math.max(1, ...rows.flatMap((r) => [r.committed, r.completed]), v.average ?? 0);
        const slot = (W - L - R) / Math.max(1, rows.length);
        const bar = Math.min(34, slot / 2.6);
        const y = (n: number) => T + (1 - n / top) * (H - T - B);
        return (
            <div data-chart-frame style="overflow-x:auto">
                <svg data-velocity-chart viewBox={`0 0 ${W} ${H}`} width={W} height={H} role="group" aria-label="Velocity: committed and completed points per sprint. The data table below has every figure." style="max-width:none">
                    <line x1={L} y1={y(0)} x2={W - R} y2={y(0)} stroke="currentColor" stroke-opacity=".4" />
                    {[0, 0.5, 1].map((f) => (
                        <text x={L - 6} y={y(top * f) + 4} text-anchor="end" font-size="11" fill="currentColor">
                            {Math.round(top * f)}
                        </text>
                    ))}
                    {rows.map((r, i) => {
                        const cx = L + slot * i + slot / 2;
                        const mk = (kind: "committed" | "completed", value: number, dx: number) => (
                            <g
                                data-bar={kind}
                                data-sprint={r.sprint.name}
                                tabindex="0"
                                role="button"
                                aria-label={`${r.sprint.name}: ${kind} ${pts(value)}. Open the items.`}
                                style="cursor:pointer"
                                onclick={() => showVelocity(r, kind)}
                                onkeydown={(e: KeyboardEvent) => void ((e.key === "Enter" || e.key === " ") && (e.preventDefault(), showVelocity(r, kind)))}
                            >
                                <rect x={cx + dx} y={y(value)} width={bar} height={Math.max(1, y(0) - y(value))} fill={kind === "completed" ? "currentColor" : "none"} stroke="currentColor" stroke-width="2" stroke-dasharray={kind === "committed" ? "4 3" : undefined} />
                                <text x={cx + dx + bar / 2} y={y(value) - 4} text-anchor="middle" font-size="11" fill="currentColor">
                                    {value}
                                </text>
                            </g>
                        );
                        return [
                            mk("committed", r.committed, -bar - 1),
                            mk("completed", r.completed, 1),
                            <text x={cx} y={H - 22} text-anchor="middle" font-size="11" fill="currentColor">
                                {r.sprint.name.length > 14 ? `${r.sprint.name.slice(0, 13)}…` : r.sprint.name}
                            </text>,
                        ];
                    })}
                    {v.average != null && (
                        <g data-average-line>
                            <line x1={L} y1={y(v.average)} x2={W - R} y2={y(v.average)} stroke="currentColor" stroke-width="2" stroke-dasharray="1 5" stroke-linecap="round" />
                            <text x={W - R} y={y(v.average) - 5} text-anchor="end" font-size="11" fill="currentColor">
                                Average {v.average} ({v.averageOf} sprints)
                            </text>
                        </g>
                    )}
                </svg>
            </div>
        );
    };

    const velocityView = () => {
        const v = velocity;
        if (!v) return <p class="vp:h-24 vp:skeleton" />;
        const rows = v.sprints.filter((r) => !r.unavailable);
        if (v.completedSprints === 0)
            return <p data-report-state="no-sprints">Velocity needs at least one completed sprint. Complete the active sprint to see it here.</p>;
        return (
            <div data-velocity>
                {rows.length === 1 && <p data-report-state="first-sprint">First sprint. A trend needs at least 2 sprints.</p>}
                {v.hidden ? (
                    <p data-muted data-hidden-note>
                        Figures count the items you can see; {plural(v.hidden, "item")} {v.hidden === 1 ? "is" : "are"} hidden from you.
                    </p>
                ) : null}
                {velocityChart(v)}
                <ul data-legend aria-label="Legend">
                    <li>Committed: dashed outline (points in the sprint when it started)</li>
                    <li>Completed: solid bar (points Done when it was completed)</li>
                    {v.average != null && <li>Average completed: dotted line, over {plural(v.averageOf, "sprint")}</li>}
                    <li>
                        Showing {v.shown} of {plural(v.completedSprints, "completed sprint")}.
                    </li>
                </ul>
                <table data-velocity-table aria-label="Velocity data">
                    <thead>
                        <tr>
                            {["Sprint", "Dates", "Committed", "Completed", "Added after start", "Removed after start", "Agent share"].map((h) => (
                                <th scope="col">{h}</th>
                            ))}
                        </tr>
                    </thead>
                    <tbody>
                        {rows.map((r) => (
                            <tr data-velocity-row={r.sprint.name}>
                                <th scope="row">{r.sprint.name}</th>
                                <td>
                                    {shortDay(r.sprint.startDate)} to {shortDay(r.sprint.endDate)}
                                </td>
                                <td>
                                    <button type="button" class="vp:link" data-cell="committed" onclick={() => showVelocity(r, "committed")}>
                                        {r.committed}
                                    </button>
                                    {r.notEstimated ? ` (${r.notEstimated} not estimated)` : ""}
                                </td>
                                <td>
                                    <button type="button" class="vp:link" data-cell="completed" onclick={() => showVelocity(r, "completed")}>
                                        {r.completed}
                                    </button>
                                </td>
                                <td>{r.addedPoints}</td>
                                <td>{r.removedPoints}</td>
                                <td>
                                    {r.agentShare} {r.agentShare > 0 && <span data-agent-word>Agent</span>}
                                </td>
                            </tr>
                        ))}
                    </tbody>
                </table>
            </div>
        );
    };

    const pickTab = (t: Tab) => {
        tab = t;
        drill = null;
    };
    // arrow keys move between the report tabs (Home/End jump to the ends) and focus follows the choice
    const tabKey = (e: KeyboardEvent) => {
        const at = TABS.indexOf(tab);
        const next = e.key === "ArrowRight" ? (at + 1) % TABS.length : e.key === "ArrowLeft" ? (at + TABS.length - 1) % TABS.length : e.key === "Home" ? 0 : e.key === "End" ? TABS.length - 1 : -1;
        if (next < 0) return;
        e.preventDefault();
        pickTab(TABS[next]);
        const list = (e.currentTarget as HTMLElement).parentElement;
        m.redraw.sync();
        (list?.querySelector(`[data-report-tab="${TABS[next]}"]`) as HTMLElement | null)?.focus();
    };

    return {
        oninit: () => {
            start();
        },
        view: () => {
            if (loadedFor !== project()) start();
            const sprints = board?.sprints ?? [];
            return (
                <section data-report>
                    <div data-report-bar style="display:flex;gap:.5rem;align-items:center;flex-wrap:wrap">
                        <div role="tablist" aria-label="Report" data-report-tabs style="display:flex;gap:.25rem">
                            {TABS.map((t) => (
                                <button
                                    type="button"
                                    role="tab"
                                    class="vp:btn vp:btn-sm"
                                    id={`report-tab-${t}`}
                                    data-report-tab={t}
                                    aria-selected={tab === t ? "true" : "false"}
                                    aria-controls="report-panel"
                                    tabindex={tab === t ? 0 : -1}
                                    onclick={() => pickTab(t)}
                                    onkeydown={tabKey}
                                >
                                    {t === "burndown" ? "Burndown" : "Velocity"}
                                </button>
                            ))}
                        </div>
                        {tab === "burndown" && sprints.length > 0 && (
                            <label>
                                <span data-sr>Sprint</span>
                                <select
                                    class="vp:select vp:select-sm"
                                    name="report-sprint"
                                    aria-label="Sprint"
                                    value={sprintId}
                                    onchange={(e: globalThis.Event) => {
                                        sprintId = (e.target as HTMLSelectElement).value;
                                        loadBurndown();
                                    }}
                                >
                                    {sprints.map((s) => (
                                        <option value={s.id} selected={s.id === sprintId}>
                                            {s.name} ({s.state})
                                        </option>
                                    ))}
                                </select>
                            </label>
                        )}
                    </div>
                    {error && (
                        <p data-error role="alert">
                            {error}
                        </p>
                    )}
                    <div data-report-body id="report-panel" role="tabpanel" aria-labelledby={`report-tab-${tab}`} style="display:flex;gap:1rem;flex-wrap:wrap">
                        <div data-report-main style="flex:1 1 420px;min-width:0">
                            {board && sprints.length === 0 && tab === "burndown" ? <p data-report-state="no-sprint">No sprints yet. Make one in the Backlog to see its burndown.</p> : tab === "burndown" ? burndownView() : velocityView()}
                        </div>
                        {drill && <div style="flex:1 1 280px">{drillPanel(drill, () => (drill = null), open)}</div>}
                    </div>
                </section>
            );
        },
    };
};
