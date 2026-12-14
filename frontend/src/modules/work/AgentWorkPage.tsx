import m from "mithril";
import { ChartBoard } from "@elements/ChartBoard";
import { PageWrapper } from "@elements/PageWrapper";
import { completedTable, costNote, day, duration, get, money, passRate, problem, type Metrics, type Row } from "./agentWork";

/** "Agent work" (/bi/agent-work): the built-in dashboard over the work tracker. Every number opens its items. */

type Dashboard = {
    weeks: Array<string>;
    teams: Array<string>;
    agents: Array<{ id: string; name: string; team: string }>;
    totals: Metrics;
    byTeam: Array<{ team: string; metrics: Metrics }>;
    byAgent: Array<{ id: string; name: string; team: string; metrics: Metrics }>;
    items: Array<Row>;
};
type Pick = (r: Row) => boolean;

const DEFAULTS = { team: "", who: "all", agent: "", weeks: "8" };

export const AgentWorkPage: m.ClosureComponent = () => {
    const filter = { ...DEFAULTS };
    let data: Dashboard | null = null,
        error = "",
        asked = 0,
        drill: { title: string; pick: Pick } | null = null;

    const writeUrl = () => {
        const params = Object.fromEntries(Object.entries(filter).filter(([k, x]) => x && x !== DEFAULTS[k as keyof typeof DEFAULTS]));
        m.route.set("/bi/agent-work", params, { replace: true });
    };
    const load = () => {
        const request = ++asked,
            query = Object.entries(filter)
                .filter(([, v]) => v)
                .map(([k, v]) => `${k}=${encodeURIComponent(v)}`)
                .join("&");
        error = "";
        get<Dashboard>(`/work-tracker/agent-work?${query}`)
            .then((r) => {
                if (request !== asked) return;
                data = r;
                // only agents can be filtered on: the server ignored any other id, so drop it from the page and URL too
                if (filter.agent && !r.agents.some((a) => a.id === filter.agent)) {
                    filter.agent = "";
                    writeUrl();
                }
            })
            .catch((e) => request === asked && ((data = null), (error = problem(e))))
            .finally(() => m.redraw());
    };
    const set = (name: keyof typeof DEFAULTS, v: string) => {
        filter[name] = v;
        drill = null;
        writeUrl();
        load();
    };
    const open = (title: string, pick: Pick) => {
        drill = { title, pick };
        requestAnimationFrame(() => document.querySelector<HTMLElement>("[data-drill]")?.focus());
    };
    /** A number that lists the items behind it. */
    const number = (text: string, title: string, pick: Pick) => (
        <button type="button" data-number aria-label={`${title}: ${text}. Show items`} onclick={() => open(title, pick)}>
            {text}
        </button>
    );
    const tile = (name: string, text: string, pick: Pick, note?: string) => (
        <div data-tile={name}>
            <span>{name}</span>
            <b>{number(text, name, pick)}</b>
            {note && <small>{note}</small>}
        </div>
    );
    const cells = (x: Metrics, title: string, pick: Pick) => [
        <td>{number(String(x.completed), title, pick)}</td>,
        <td>{number(duration(x.medianCycleHours), `${title}, cycle time`, (r) => pick(r) && r.cycleHours != null)}</td>,
        <td>{number(passRate(x), `${title}, reviewed`, (r) => pick(r) && r.reviewed)}</td>,
        <td>
            {number(money(x.costPerItem), `${title}, with a cost`, (r) => pick(r) && r.costUsd != null)} <small>{costNote(x)}</small>
        </td>,
    ];
    const HEAD = ["Completed", "Median cycle time", "First-time review pass", "Cost per item"];

    const chart = (d: Dashboard) => {
        const teams = d.byTeam.map((t) => t.team),
            count = (week: string, team: string) => d.items.filter((r) => r.week === week && r.team === team).length;
        const option = {
            aria: { enabled: true, decal: { show: true } },
            tooltip: { trigger: "axis" },
            legend: { bottom: 0 },
            grid: { left: 40, right: 12, top: 16, bottom: 48 },
            xAxis: { type: "category", data: d.weeks.map(day) },
            yAxis: { type: "value", minInterval: 1 },
            series: teams.map((team) => ({ name: team, type: "bar", stack: "completed", data: d.weeks.map((w) => count(w, team)) })),
        };
        return (
            <section aria-label="Completed per week">
                <h2>Completed per week</h2>
                <div data-chart>{[m(ChartBoard, { key: JSON.stringify(option.series) + d.weeks.join(), option: option as any })]}</div>
                <details>
                    <summary>Table view</summary>
                    <table data-work-table data-weeks>
                        <thead>
                            <tr>
                                <th scope="col">Week from Monday</th>
                                {teams.map((t) => (
                                    <th scope="col">{t}</th>
                                ))}
                            </tr>
                        </thead>
                        <tbody>
                            {d.weeks.map((w) => (
                                <tr>
                                    <th scope="row">{day(w)}</th>
                                    {teams.map((t) => (
                                        <td>{number(String(count(w, t)), `${t}, week of ${day(w)}`, (r) => r.week === w && r.team === t)}</td>
                                    ))}
                                </tr>
                            ))}
                        </tbody>
                    </table>
                </details>
            </section>
        );
    };

    const body = (d: Dashboard) => {
        const t = d.totals;
        return [
            <div data-tiles>
                {tile("Items completed", String(t.completed), () => true)}
                {tile("Median cycle time", duration(t.medianCycleHours), (r) => r.cycleHours != null, `from ${t.cycleCount} of ${t.completed}`)}
                {tile("First-time review pass", passRate(t), (r) => r.reviewed)}
                {tile("Median wait for review", duration(t.medianWaitHours), (r) => r.waited)}
                {tile("Cost per item", money(t.costPerItem), (r) => r.costUsd != null, costNote(t))}
            </div>,
            drill && (
                <section data-drill tabindex={-1} aria-label={drill.title}>
                    <header data-head>
                        <h2>{drill.title}</h2>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (drill = null)}>
                            Close list
                        </button>
                    </header>
                    {completedTable(d.items.filter(drill.pick), `${d.items.filter(drill.pick).length} items`)}
                </section>
            ),
            !d.items.length ? (
                <p data-muted>No completed items match these filters.</p>
            ) : (
                [
                    chart(d),
                    <section aria-label="By team">
                        <h2>By team</h2>
                        <div data-scroll>
                            <table data-work-table data-by-team>
                                <thead>
                                    <tr>
                                        {["Team", ...HEAD].map((h) => (
                                            <th scope="col">{h}</th>
                                        ))}
                                    </tr>
                                </thead>
                                <tbody>
                                    {d.byTeam.map((x) => (
                                        <tr>
                                            <th scope="row">{x.team}</th>
                                            {cells(x.metrics, x.team, (r) => r.team === x.team)}
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                        </div>
                    </section>,
                    <section aria-label="By agent">
                        <h2>By agent</h2>
                        {d.byAgent.length ? (
                            <div data-scroll>
                                <table data-work-table data-by-agent>
                                    <thead>
                                        <tr>
                                            {["Agent", "Team", ...HEAD].map((h) => (
                                                <th scope="col">{h}</th>
                                            ))}
                                        </tr>
                                    </thead>
                                    <tbody>
                                        {d.byAgent.map((x) => (
                                            <tr>
                                                <th scope="row">{m(m.route.Link, { href: `/agents/${x.id}` }, x.name)}</th>
                                                <td>{x.team}</td>
                                                {cells(x.metrics, x.name, (r) => r.doneBy?.id === x.id)}
                                            </tr>
                                        ))}
                                    </tbody>
                                </table>
                            </div>
                        ) : (
                            <p data-muted>No items completed by agents.</p>
                        )}
                    </section>,
                ]
            ),
        ];
    };

    const field = (name: string, key: keyof typeof DEFAULTS, options: Array<[string, string]>) => (
        <label data-field>
            <span>{name}</span>
            <select
                class="vp:select vp:select-sm"
                name={key}
                // the options arrive with the data: set the choice once they exist
                onupdate={(v: m.VnodeDOM) => ((v.dom as HTMLSelectElement).value = filter[key])}
                oncreate={(v: m.VnodeDOM) => ((v.dom as HTMLSelectElement).value = filter[key])}
                onchange={(e: Event) => set(key, (e.target as HTMLSelectElement).value)}
            >
                {options.map(([value, text]) => (
                    <option value={value}>{text}</option>
                ))}
            </select>
        </label>
    );

    return {
        oninit: () => {
            document.title = "Agent work";
            for (const key of Object.keys(DEFAULTS) as Array<keyof typeof DEFAULTS>) filter[key] = String(m.route.param(key) ?? DEFAULTS[key]);
            // not an id at all: the API couldn't read it
            if (filter.agent && !/^\d{1,18}$/.test(filter.agent)) {
                filter.agent = "";
                writeUrl();
            }
            load();
        },
        view: () =>
            m(
                PageWrapper,
                { className: "WorkPage" },
                <section data-work data-agent-work>
                    <header data-head>
                        <h1>Agent work</h1>
                        <span data-label>Built-in</span>
                    </header>
                    <div data-filters role="search" aria-label="Filter agent work">
                        {field("Team", "team", [["", "All teams"], ...(data?.teams ?? []).map((t): [string, string] => [t, t])])}
                        {field("Who", "who", [
                            ["all", "Agents and people"],
                            ["agents", "Agents"],
                            ["people", "People"],
                        ])}
                        {field("Agent", "agent", [["", "All agents"], ...(data?.agents ?? []).map((a): [string, string] => [a.id, a.name])])}
                        {field("Period", "weeks", [
                            ["4", "Last 4 weeks"],
                            ["8", "Last 8 weeks"],
                            ["12", "Last 12 weeks"],
                        ])}
                    </div>
                    {error ? (
                        <p data-error role="alert">
                            {error}
                        </p>
                    ) : !data ? (
                        <p class="vp:h-24 vp:skeleton" />
                    ) : (
                        body(data)
                    )}
                </section>,
            ),
    };
};
