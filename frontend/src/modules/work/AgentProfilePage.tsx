import m from "mithril";
import { PageWrapper } from "@elements/PageWrapper";
import { completedTable, costNote, day, get, itemLink, localDay, money, problem, type Metrics, type Row } from "./agentWork";
import { describeEvent, label, type Event } from "./model";

/** Agent profile (/agents/{id}): everything one AI agent produced, each entry linked to its source. */

type Profile = {
    agent: { id: string; name: string; role: string };
    totals: Metrics;
    completed: Array<Row>;
    inProgress: Array<{ id: string; projectId: string; key: string; title: string; status: string }>;
    documents: Array<{ id: string; name: string; createdAt: string }>;
    recordings: Array<{ title: string; url: string; itemKey?: string | null }>;
    pullRequests: Array<{ title: string; url: string; itemKey: string; itemId: string; projectId: string; mergedDate?: string | null; recordedBy?: string | null }>;
    activity: Array<{ at: string; actor: string; type: string; itemKey?: string | null; field?: string | null; oldValue?: string | null; newValue?: string | null }>;
};

const out = (url: string, text: string) =>
    url.startsWith("/") ? (
        m(m.route.Link, { href: url }, text)
    ) : (
        <a href={url} target="_blank" rel="noopener noreferrer">
            {text}
        </a>
    );

const what = (a: Profile["activity"][number]) =>
    a.type === "document" ? `created the document “${a.newValue ?? ""}”` : a.type === "recording" ? `recorded “${a.newValue ?? ""}”` : describeEvent({ ...a, itemId: a.itemKey } as unknown as Event);

export const AgentProfilePage: m.ClosureComponent = () => {
    let data: Profile | null = null,
        error = "",
        days = "30",
        shownId = "",
        asked = 0;
    const load = () => {
        const id = (shownId = m.route.param("id")),
            request = ++asked;
        error = "";
        get<Profile>(`/work-tracker/agents/${encodeURIComponent(id)}?days=${days}`)
            .then((r) => request === asked && (data = r))
            .catch((e) => request === asked && ((data = null), (error = /^\d+$/.test(id) ? problem(e) : "Agent not found.")))
            .finally(() => m.redraw());
    };
    const tile = (name: string, value: m.Children, note?: string) => (
        <div data-tile={name}>
            <span>{name}</span>
            <b>{value}</b>
            {note && <small>{note}</small>}
        </div>
    );
    const section = (title: string, empty: string, rows: Array<m.Children>) => (
        <section aria-label={title}>
            <h2>{title}</h2>
            {rows.length ? <ul>{rows}</ul> : <p data-muted>{empty}</p>}
        </section>
    );
    const body = (p: Profile) => [
        <div data-tiles>
            {tile("Completed", p.totals.completed)}
            {tile("In progress", p.inProgress.length, "now")}
            {tile("Documents", p.documents.length)}
            {tile("Recordings", p.recordings.length)}
            {tile("Pull requests", p.pullRequests.length)}
            {tile("Cost per item", money(p.totals.costPerItem), costNote(p.totals))}
        </div>,
        <section aria-label="Completed">
            <h2>Completed</h2>
            {completedTable(p.completed, "Completed items")}
        </section>,
        section(
            "In progress",
            "Nothing in progress.",
            p.inProgress.map((i) => (
                <li>
                    {itemLink(i, `${i.key} ${i.title}`)} <span data-label>{label(i.status)}</span>
                </li>
            )),
        ),
        section(
            "Documents",
            "No documents you can open.",
            p.documents.map((d) => (
                <li>
                    {out(`/workiq/file/${d.id}`, d.name)} <small>{localDay(d.createdAt)}</small>
                </li>
            )),
        ),
        section(
            "Recordings",
            "No recordings.",
            p.recordings.map((r) => (
                <li>
                    {out(r.url, r.title)} {r.itemKey && <small>evidence on {r.itemKey}</small>}
                </li>
            )),
        ),
        section(
            "Pull requests",
            "No pull requests.",
            p.pullRequests.map((r) => (
                <li>
                    {out(r.url, r.title)} <small>{itemLink({ id: r.itemId, projectId: r.projectId }, r.itemKey)}</small>{" "}
                    {r.mergedDate ? (
                        <span data-label>
                            Merged {day(r.mergedDate)}, recorded by {r.recordedBy}
                        </span>
                    ) : (
                        <span data-muted>Merge not recorded</span>
                    )}
                </li>
            )),
        ),
        section(
            "Recent activity",
            "No activity in this period.",
            p.activity.map((a) => (
                <li data-activity>
                    {a.itemKey && <b>{a.itemKey} </b>}
                    <b>{a.actor}</b> {what(a)} <small>{new Date(a.at).toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" })}</small>
                </li>
            )),
        ),
    ];

    return {
        oninit: () => load(),
        onupdate: () => {
            if (m.route.param("id") !== shownId) load();
        },
        view: () => {
            document.title = data?.agent.name ?? "Agent";
            return m(
                PageWrapper,
                { className: "WorkPage" },
                <section data-work data-agent-profile>
                    {error ? (
                        <p data-error role="alert">
                            {error}
                        </p>
                    ) : !data ? (
                        <p class="vp:h-24 vp:skeleton" />
                    ) : (
                        [
                            <header data-head>
                                <h1>{data.agent.name}</h1>
                                <span data-agent-badge>AI agent</span>
                                <span data-label>{data.agent.role}</span>
                                <span data-spacer />
                                <label data-field>
                                    <span>Period</span>
                                    <select class="vp:select vp:select-sm" name="days" value={days} onchange={(e: globalThis.Event) => ((days = (e.target as HTMLSelectElement).value), load())}>
                                        <option value="7">Last 7 days</option>
                                        <option value="30">Last 30 days</option>
                                        <option value="90">Last 90 days</option>
                                        <option value="0">All time</option>
                                    </select>
                                </label>
                            </header>,
                            ...body(data),
                        ]
                    )}
                </section>,
            );
        },
    };
};
