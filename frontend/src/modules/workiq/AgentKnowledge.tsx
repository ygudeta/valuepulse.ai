import m from "mithril";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { PageWrapper } from "@elements/PageWrapper";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";

/** Agent memory, code maps and map drawings (WorkIQ). */

const api = <T,>(method: string, url: string, body?: object | null, params?: Record<string, unknown>) =>
    $U.http.query<T>({ method: method as any, url, params, body, background: method == "GET" });
const why = (e: any): string => e?.response?.message ?? e?.message ?? "Something went wrong.";
const when = (d?: string | null) => (d ? new Date(d).toLocaleString() : "never");
const short = (c?: string | null) => (c ? c.slice(0, 8) : "none");
const picture = (svg: string) => "data:image/svg+xml;charset=utf-8," + encodeURIComponent(svg);
const route = (path: string) => m.route.set(path);

const BTN = "vp:btn vp:btn-sm";
const CARD = "vp:rounded-lg vp:border vp:border-base-300 vp:p-3 vp:mb-3";
const INPUT = "vp:input vp:input-sm vp:input-bordered vp:w-full";
const MUTED = "vp:text-sm vp:opacity-70";

const shell = (title: string, ...body: m.Children[]) =>
    m(
        PageWrapper,
        { className: "AgentKnowledge" },
        <section class="vp:p-4 vp:w-full vp:max-w-5xl vp:mx-auto vp:overflow-auto" data-knowledge>
            <a class={MUTED} href="#" onclick={(e: Event) => (e.preventDefault(), route($V.routes.list.workiq))}>
                ← WorkIQ
            </a>
            <h1 class="vp:text-xl vp:font-semibold vp:my-2">{title}</h1>
            {body}
        </section>,
    );
const problem = (text: string) => text && <p role="alert" class="vp:alert vp:alert-error vp:mb-3">{text}</p>;

/* ---------------- memory ---------------- */

type Agent = { id: number; name: string; owner?: string };
type Link = { type: string; target: string; mapId?: number | null };
type Note = {
    id: number; agentId: number; title: string; type: string; text: string; tags: string[]; links: Link[]; sourceTask?: string;
    version: number; author?: string; updatedAt: string; editedBy?: string; lastUsedAt?: string; deletedAt?: string;
    needsChecking?: string; suggestion?: { title: string; text: string } | null;
};
type Read = { id: number; task: string; at: string; matched: number; notes: Array<{ id: number; version: number; title: string; text: string }> };

export const AgentMemoryPage: m.ClosureComponent = () => {
    let agents: Agent[] | null = null;
    let agent = 0;
    let tab: "notes" | "deleted" | "reads" = "notes";
    let notes: Note[] = [];
    let reads: Read[] = [];
    let open: Note | null = null;
    let edit: { title: string; type: string; text: string; tags: string } | null = null;
    let search = "";
    let error = "";
    let shown: string | undefined;

    const run = async (f: () => Promise<unknown>) => {
        error = "";
        try {
            await f();
        } catch (e) {
            error = why(e);
        }
        m.redraw();
    };
    const load = () =>
        run(async () => {
            if (!agent) return;
            if (tab == "reads") reads = await api<Read[]>("GET", "/workiq/memory/reads", null, { agentId: agent });
            else
                notes = await api<Note[]>("GET", "/workiq/memory", null, {
                    agentId: agent,
                    deleted: tab == "deleted",
                    ...(search ? { q: search } : {}),
                });
        });
    const show = (id?: string) =>
        run(async () => {
            open = null;
            edit = null;
            if (id) {
                open = await api<Note>("GET", `/workiq/memory/${id}`);
                agent = open.agentId;
            }
            agents ??= await api<Agent[]>("GET", "/workiq/memory/agents");
            agent ||= agents[0]?.id ?? 0;
            await load();
        });
    const act = (f: () => Promise<Note | unknown>, close = false) =>
        run(async () => {
            const result = await f();
            edit = null;
            if (close) route($V.routes.list.workiqmemory);
            else if (open) open = result as Note;
            await load();
        });
    const switchTo = (next: typeof tab) => {
        tab = next;
        if (open) route($V.routes.list.workiqmemory);
        load();
    };

    const noteView = (n: Note) => (
        <article class={CARD} data-memory-note>
            {edit ? (
                <form
                    onsubmit={(e: Event) => {
                        e.preventDefault();
                        const d = edit!;
                        act(() => api("PUT", `/workiq/memory/${n.id}`, { ...d, tags: d.tags.split(",") }));
                    }}
                >
                    <label class={MUTED}>
                        Title
                        <input class={INPUT} data-memory-title value={edit.title} oninput={(e: any) => (edit!.title = e.target.value)} />
                    </label>
                    <label class={MUTED}>
                        Type
                        <select class="vp:select vp:select-sm vp:w-full" value={edit.type} onchange={(e: any) => (edit!.type = e.target.value)}>
                            {["lesson", "feedback", "gotcha", "decision"].map((t) => <option value={t}>{t}</option>)}
                        </select>
                    </label>
                    <label class={MUTED}>
                        Text
                        <textarea class="vp:textarea vp:textarea-bordered vp:w-full" rows={6} data-memory-text value={edit.text} oninput={(e: any) => (edit!.text = e.target.value)} />
                    </label>
                    <label class={MUTED}>
                        Tags (comma separated)
                        <input class={INPUT} value={edit.tags} oninput={(e: any) => (edit!.tags = e.target.value)} />
                    </label>
                    <button class={`${BTN} vp:btn-primary vp:mt-2 vp:mr-2`} type="submit">Save</button>
                    <button class={BTN} type="button" onclick={() => (edit = null)}>Cancel</button>
                </form>
            ) : (
                <div>
                    <h2 class="vp:font-semibold">{n.title}</h2>
                    <p class={MUTED}>
                        {n.type} · version {n.version} · by {n.author}
                        {n.editedBy ? ` · Edited by ${n.editedBy}` : ""} · last used {when(n.lastUsedAt)}
                    </p>
                    <p class="vp:whitespace-pre-wrap vp:my-2">{n.text}</p>
                    {n.tags.length > 0 && <p class={MUTED}>Tags: {n.tags.join(", ")}</p>}
                    {n.links.length > 0 && <p class={MUTED}>Links: {n.links.map((l) => `${l.type}: ${l.target}`).join(", ")}</p>}
                    {n.sourceTask && <p class={MUTED}>Source task: {n.sourceTask}</p>}
                    {n.needsChecking && (
                        <div class="vp:alert vp:alert-warning vp:my-2" data-needs-checking>
                            <span>Needs checking: {n.needsChecking}</span>
                            <button class={BTN} type="button" onclick={() => act(() => api("POST", `/workiq/memory/${n.id}/confirm`))}>Confirm</button>
                        </div>
                    )}
                    {n.suggestion && (
                        <div class={CARD} data-suggestion>
                            <b>Suggested by the agent</b>
                            <p>{n.suggestion.title}</p>
                            <p class="vp:whitespace-pre-wrap vp:my-2">{n.suggestion.text}</p>
                            {[true, false].map((accept) => (
                                <button class={`${BTN} vp:mr-2`} type="button" onclick={() => act(() => api("POST", `/workiq/memory/${n.id}/suggestion`, { accept }))}>
                                    {accept ? "Accept" : "Dismiss"}
                                </button>
                            ))}
                        </div>
                    )}
                    <button class={`${BTN} vp:mr-2 vp:mt-2`} type="button" data-memory-edit onclick={() => (edit = { title: n.title, type: n.type, text: n.text, tags: n.tags.join(", ") })}>
                        Edit
                    </button>
                    <button
                        class={`${BTN} vp:btn-error vp:mt-2`}
                        type="button"
                        data-memory-delete
                        onclick={async () => {
                            if (await WorkIqDialog.confirm({ title: "Delete this memory?", message: "The agent stops getting it. You can restore it for 30 days.", ok: "Delete", danger: true }))
                                act(() => api("DELETE", `/workiq/memory/${n.id}`), true);
                        }}
                    >
                        Delete
                    </button>
                </div>
            )}
        </article>
    );

    return {
        view: () => {
            const id = m.route.param("id");
            if (shown !== (id ?? "")) ((shown = id ?? ""), show(id));
            return shell(
                "Agent memory",
                problem(error),
                agents && agents.length == 0 && <p>You are not responsible for any agent, so there is no memory to show.</p>,
                agents && agents.length > 0 && (
                    <div>
                        <label class={MUTED}>
                            Agent
                            <select
                                class="vp:select vp:select-sm vp:w-full vp:mb-3"
                                data-memory-agent
                                value={agent}
                                onchange={(e: any) => ((agent = Number(e.target.value)), switchTo(tab))}
                            >
                                {agents.map((a) => <option value={a.id}>{a.name}{a.owner ? ` (responsible: ${a.owner})` : ""}</option>)}
                            </select>
                        </label>
                        <div role="tablist" class="vp:tabs vp:tabs-border vp:mb-3">
                            {(["notes", "deleted", "reads"] as const).map((t) => (
                                <button type="button" role="tab" aria-selected={tab == t ? "true" : "false"} class={`vp:tab ${tab == t ? "vp:tab-active" : ""}`} onclick={() => switchTo(t)}>
                                    {t == "notes" ? "Notes" : t == "deleted" ? "Deleted" : "Reads"}
                                </button>
                            ))}
                        </div>
                        {open && noteView(open)}
                        {tab == "notes" && (
                            <form onsubmit={(e: Event) => (e.preventDefault(), load())}>
                                <input class={`${INPUT} vp:mb-3`} type="search" aria-label="Search memory" placeholder="Search memory" value={search} oninput={(e: any) => (search = e.target.value)} />
                            </form>
                        )}
                        {tab != "reads" &&
                            (notes.length == 0 ? (
                                <p class={MUTED}>{tab == "notes" ? "No memories yet." : "Nothing deleted in the last 30 days."}</p>
                            ) : (
                                notes.map((n) => (
                                    <div class={CARD} data-memory-row>
                                        {tab == "notes" ? (
                                            <a href="#" class="vp:link vp:font-medium" onclick={(e: Event) => (e.preventDefault(), route(`/workiq/memory/${n.id}`))}>{n.title}</a>
                                        ) : (
                                            <span>
                                                <b class="vp:mr-2">{n.title}</b>
                                                <button class={BTN} type="button" onclick={() => act(() => api("POST", `/workiq/memory/${n.id}/restore`))}>Restore</button>
                                            </span>
                                        )}
                                        <p class={MUTED}>
                                            {n.type} · {n.tags.join(", ")}
                                            {n.editedBy ? ` · Edited by ${n.editedBy}` : ""}
                                            {n.needsChecking ? " · Needs checking" : ""}
                                            {n.suggestion ? " · Has a suggestion" : ""}
                                        </p>
                                    </div>
                                ))
                            ))}
                        {tab == "reads" &&
                            (reads.length == 0 ? (
                                <p class={MUTED}>This agent has not recalled its memory yet.</p>
                            ) : (
                                reads.map((r) => (
                                    <div class={CARD} data-memory-read>
                                        <b>{r.task}</b>
                                        <p class={MUTED}>{when(r.at)} · {r.notes.length} of {r.matched} matching notes given</p>
                                        <ul>
                                            {r.notes.map((n) => (
                                                <li>
                                                    <a href="#" class="vp:link" onclick={(e: Event) => (e.preventDefault(), (tab = "notes"), route(`/workiq/memory/${n.id}`))}>
                                                        {n.title} (version {n.version})
                                                    </a>
                                                    <details>
                                                        <summary class={MUTED}>As it was given</summary>
                                                        <p class="vp:whitespace-pre-wrap">{n.text}</p>
                                                    </details>
                                                </li>
                                            ))}
                                        </ul>
                                    </div>
                                ))
                            ))}
                    </div>
                ),
            );
        },
    };
};

/* ---------------- code maps ---------------- */

type Map_ = { id: number; name: string; url: string; branch: string; commit?: string; checkedAt?: string; status: string; error?: string; canEdit: boolean };
type Change = { key: string; title: string; change: string; wikiPageId: number; suggested: boolean; commits: Array<{ sha: string; subject: string }>; before?: string; after?: string };
type Entry = { userId?: number | null; teamKey?: string | null; role: string; name?: string | null };
type Detail = {
    map: Map_; createdBy?: string; access: Entry[];
    pages: Array<{ id: number; title: string; wikiPageId: number; commit?: string; suggested: boolean; drawing: boolean }>;
    lastRefresh?: { at: string; to?: string; status: string; error?: string; trigger: string; changes: Change[] } | null;
};
const STATUS: Record<string, string> = { never: "Not refreshed yet", ok: "Up to date", failed: "Failed" };

export const CodeMapsPage: m.ClosureComponent = () => {
    let maps: Map_[] | null = null;
    let detail: Detail | null = null;
    let teams: Array<{ key: string; name: string }> = [];
    let people: Array<{ id: number; name: string }> = [];
    let form: { url: string; branch: string; token: string; name: string } | null = null;
    let role = "viewer";
    let error = "";
    let busy = false;
    let shown: string | undefined;
    let timer: number | undefined;

    const run = async (f: () => Promise<unknown>) => {
        error = "";
        busy = true;
        try {
            await f();
        } catch (e) {
            error = why(e);
        }
        busy = false;
        m.redraw();
    };
    const load = (id?: string) =>
        run(async () => {
            if (!id) {
                detail = null;
                maps = await api<Map_[]>("GET", "/workiq/codemaps");
                return;
            }
            if (String(detail?.map.id) != id) detail = null;
            detail = await api<Detail>("GET", `/workiq/codemaps/${id}`);
            teams = await api<typeof teams>("GET", "/workiq/teams");
        });
    const refresh = (id: number) => run(async () => (detail = await api<Detail>("POST", `/workiq/codemaps/${id}/refresh`)));
    const share = (entries: Entry[]) =>
        run(async () => {
            detail = await api<Detail>("PUT", `/workiq/codemaps/${detail!.map.id}/access`, { entries });
            people = [];
        });
    const connect = (e: Event) => {
        e.preventDefault();
        run(async () => {
            const made = await api<Map_>("POST", "/workiq/codemaps", form!);
            form = null;
            await api("POST", `/workiq/codemaps/${made.id}/refresh`);
            route(`/workiq/codemaps/${made.id}`);
        });
    };
    const field = (label: string, key: "url" | "branch" | "token" | "name", type = "text") => (
        <label class={MUTED}>
            {label}
            <input class={INPUT} type={type} data-connect={key} autocomplete="off" value={form![key]} oninput={(e: any) => (form![key] = e.target.value)} />
        </label>
    );

    const detailView = (d: Detail) => (
        <div>
            <p class={MUTED}>{d.map.url} · branch {d.map.branch} · connected by {d.createdBy}</p>
            <p data-map-status class="vp:my-2">
                <b>{STATUS[d.map.status] ?? d.map.status}</b> · commit {short(d.map.commit)} · checked {when(d.map.checkedAt)}
            </p>
            {d.map.status == "failed" && problem(`${d.map.error} The pages below are from the last good refresh.`)}
            {d.map.canEdit && (
                <button class={`${BTN} vp:btn-primary vp:mr-2`} type="button" disabled={busy} data-refresh onclick={() => refresh(d.map.id)}>
                    {busy ? "Working…" : "Refresh now"}
                </button>
            )}
            <h2 class="vp:font-semibold vp:mt-4 vp:mb-2">Pages</h2>
            <ul class={CARD} data-map-pages>
                {d.pages.map((p) => (
                    <li>
                        <a href="#" class="vp:link" onclick={(e: Event) => (e.preventDefault(), route(`/workiq/wiki/page/${p.wikiPageId}`))}>{p.title}</a>
                        <span class={MUTED}> · commit {short(p.commit)}{p.suggested ? " · new version suggested" : ""}</span>
                        {p.drawing && (
                            <a href="#" class="vp:link vp:ml-2" onclick={(e: Event) => (e.preventDefault(), route(`/workiq/codemaps/${d.map.id}/drawing/${p.id}`))}>drawing</a>
                        )}
                    </li>
                ))}
            </ul>
            {d.lastRefresh && (
                <div data-last-refresh>
                    <h2 class="vp:font-semibold vp:mt-4">Last refresh</h2>
                    <p class={MUTED}>
                        {when(d.lastRefresh.at)} · {d.lastRefresh.trigger == "auto" ? "automatic" : "on request"} · {d.lastRefresh.status == "ok" ? `commit ${short(d.lastRefresh.to)}` : "Failed"}
                    </p>
                    {d.lastRefresh.error && <p>{d.lastRefresh.error}</p>}
                    {["added", "changed", "removed", "unchanged"].map((kind) =>
                        d.lastRefresh!.changes
                            .filter((c) => c.change == kind)
                            .map((c) => (
                                <div class={CARD} data-change={kind}>
                                    <span class="vp:badge vp:mr-2">{kind[0].toUpperCase() + kind.slice(1)}</span>
                                    <b>{c.title}</b>
                                    {c.suggested && <span class={MUTED}> · kept a person's text, new version suggested</span>}
                                    {c.commits.map((x) => <p class={MUTED}>{short(x.sha)} {x.subject}</p>)}
                                    {(c.before || c.after) && (
                                        <details>
                                            <summary class="vp:link">Before and after</summary>
                                            <div class="vp:grid vp:grid-cols-1 vp:md:grid-cols-2 vp:gap-2">
                                                <div><b>Before</b><pre class="vp:whitespace-pre-wrap vp:text-xs">{c.before ?? "(new)"}</pre></div>
                                                <div><b>After</b><pre class="vp:whitespace-pre-wrap vp:text-xs">{c.after ?? "(removed)"}</pre></div>
                                            </div>
                                        </details>
                                    )}
                                </div>
                            )),
                    )}
                </div>
            )}
            <h2 class="vp:font-semibold vp:mt-4 vp:mb-2">Who can see it</h2>
            <ul class={CARD} data-map-access>
                <li>{d.createdBy} (connected it, editor)</li>
                {d.access.map((a) => (
                    <li>
                        {a.name ?? teams.find((t) => t.key == a.teamKey)?.name ?? a.teamKey} ({a.role})
                        {d.map.canEdit && (
                            <button class="vp:btn vp:btn-xs vp:ml-2" type="button" onclick={() => share(d.access.filter((x) => x !== a))}>Remove</button>
                        )}
                    </li>
                ))}
            </ul>
            {d.map.canEdit && (
                <div>
                    <label class={MUTED}>
                        Role for new entries
                        <select class="vp:select vp:select-sm vp:w-full" data-access-role value={role} onchange={(e: any) => (role = e.target.value)}>
                            <option value="viewer">viewer</option>
                            <option value="editor">editor</option>
                        </select>
                    </label>
                    <input
                        class={`${INPUT} vp:my-2`}
                        type="search"
                        aria-label="Add a person or agent"
                        placeholder="Add a person or agent"
                        data-access-person
                        oninput={async (e: any) => {
                            const text = e.target.value.trim();
                            people = text ? await api<typeof people>("GET", `/workiq/codemaps/${d.map.id}/candidates`, null, { q: text }) : [];
                            m.redraw();
                        }}
                    />
                    {people.map((p) => (
                        <button class={`${BTN} vp:mr-2 vp:mb-2`} type="button" data-add-person={p.id} onclick={() => share([...d.access.filter((a) => a.userId != p.id), { userId: p.id, role }])}>
                            Add {p.name}
                        </button>
                    ))}
                    <select
                        class="vp:select vp:select-sm vp:w-full"
                        aria-label="Add a team"
                        onchange={(e: any) => {
                            const teamKey = e.target.value;
                            e.target.value = "";
                            if (teamKey) share([...d.access.filter((a) => a.teamKey != teamKey), { teamKey, role }]);
                        }}
                    >
                        <option value="">Add a team…</option>
                        {teams.map((t) => <option value={t.key}>{t.name}</option>)}
                    </select>
                    <button
                        class={`${BTN} vp:btn-error vp:mt-4`}
                        type="button"
                        onclick={async () => {
                            if (await WorkIqDialog.confirm({ title: "Remove this code map?", message: "Its pages and drawings are removed. The repository is not touched.", ok: "Remove", danger: true }))
                                run(async () => {
                                    await api("DELETE", `/workiq/codemaps/${d.map.id}`);
                                    route($V.routes.list.workiqcodemaps);
                                });
                        }}
                    >
                        Remove code map
                    </button>
                </div>
            )}
        </div>
    );

    return {
        oncreate: () => {
            // the background check can change a map while it is open
            timer = window.setInterval(() => {
                const id = m.route.param("id");
                if (id && !busy)
                    api<Detail>("GET", `/workiq/codemaps/${id}`).then((d) => ((detail = d), m.redraw()), () => undefined);
            }, 30000);
        },
        onremove: () => window.clearInterval(timer),
        view: () => {
            const id = m.route.param("id");
            if (shown !== (id ?? "")) ((shown = id ?? ""), load(id));
            if (id) return shell(detail?.map.name ?? "Code map", problem(error), detail && detailView(detail));
            return shell(
                "Code maps",
                problem(error),
                form ? (
                    <form class={CARD} onsubmit={connect}>
                        {field("Git HTTPS address", "url")}
                        {field("Branch", "branch")}
                        {field("Read token (optional, stored encrypted and never shown again)", "token", "password")}
                        {field("Name (optional)", "name")}
                        <p class={MUTED}>Only you can see the map until you add people or teams.</p>
                        <button class={`${BTN} vp:btn-primary vp:mr-2 vp:mt-2`} type="submit" disabled={busy}>{busy ? "Working…" : "Connect"}</button>
                        <button class={BTN} type="button" onclick={() => (form = null)}>Cancel</button>
                    </form>
                ) : (
                    <button class={`${BTN} vp:btn-primary vp:mb-3`} type="button" data-connect-open onclick={() => (form = { url: "", branch: "main", token: "", name: "" })}>
                        Connect repository
                    </button>
                ),
                maps?.length == 0 && <p class={MUTED}>No code maps you can see.</p>,
                maps?.map((x) => (
                    <div class={CARD} data-map-row>
                        <a href="#" class="vp:link vp:font-medium" onclick={(e: Event) => (e.preventDefault(), route(`/workiq/codemaps/${x.id}`))}>{x.name}</a>
                        <p class={MUTED}>{STATUS[x.status] ?? x.status} · commit {short(x.commit)} · checked {when(x.checkedAt)}</p>
                    </div>
                )),
            );
        },
    };
};

/* ---------------- what a map page adds to its wiki page, and the drawing ---------------- */

type MapPage = {
    id: number; mapId: number; mapName: string; title: string; wikiPageId: number; commit?: string; canEdit: boolean;
    svg?: string; source?: string; description?: string; suggestion?: string | null;
};

export const CodeDrawingPage: m.ClosureComponent = () => {
    let page: MapPage | null = null;
    let error = "";
    return {
        oninit: async () => {
            try {
                page = await api<MapPage>("GET", `/workiq/codemaps/${m.route.param("id")}/drawings/${m.route.param("page")}`);
            } catch (e) {
                error = why(e);
            }
            m.redraw();
        },
        view: () =>
            shell(
                page ? `${page.title} diagram` : "Drawing",
                problem(error),
                page?.svg && (
                    <div>
                        <p class={MUTED}>{page.mapName} · commit {short(page.commit)} · read-only, redrawn on refresh</p>
                        <div class="vp:overflow-auto vp:my-2"><img src={picture(page.svg)} alt={page.description} style="max-width:none" /></div>
                        <p>{page.description}</p>
                        <details>
                            <summary class="vp:link">Diagram source</summary>
                            <pre class="vp:text-xs">{page.source}</pre>
                        </details>
                        <button class={`${BTN} vp:mt-2`} type="button" onclick={() => route(`/workiq/wiki/page/${page!.wikiPageId}`)}>Open the page</button>
                    </div>
                ),
            ),
    };
};

/** Above a wiki page that belongs to a code map: its diagram, and a suggested new version if a person's text was kept. */
export const CodeMapBanner: m.ClosureComponent<{ pageId: number }> = () => {
    let page: MapPage | null = null;
    let shown = 0;
    const load = async (id: number) => {
        page = null;
        const got = await api<{ page: MapPage | null }>("GET", `/workiq/codemaps/by-page/${id}`).catch(() => null);
        if (shown == id) page = got?.page ?? null;
        m.redraw();
    };
    return {
        view: ({ attrs }) => {
            if (shown !== attrs.pageId) ((shown = attrs.pageId), load(shown));
            const p = page;
            if (!p) return null;
            return (
                <div data-codemap-banner>
                    <p class={MUTED}>From the code map {p.mapName}, built from commit {short(p.commit)}.</p>
                    {p.suggestion != null && (
                        <div class={CARD} data-suggestion>
                            <b>The code changed. Your text was kept; here is the new version.</b>
                            <pre class="vp:whitespace-pre-wrap vp:text-xs vp:max-h-64 vp:overflow-auto">{p.suggestion}</pre>
                            {p.canEdit &&
                                [true, false].map((accept) => (
                                    <button
                                        class={`${BTN} vp:mr-2`}
                                        type="button"
                                        onclick={async () => {
                                            await api("POST", `/workiq/codemaps/pages/${p.id}/suggestion`, { accept });
                                            window.location.reload();
                                        }}
                                    >
                                        {accept ? "Accept" : "Dismiss"}
                                    </button>
                                ))}
                        </div>
                    )}
                    {p.svg && (
                        <figure class={CARD}>
                            <a href="#" title="Open the drawing" onclick={(e: Event) => (e.preventDefault(), route(`/workiq/codemaps/${p.mapId}/drawing/${p.id}`))}>
                                <img src={picture(p.svg)} alt={p.description} style="max-width:100%" />
                            </a>
                            <figcaption class={MUTED}>{p.description}</figcaption>
                        </figure>
                    )}
                </div>
            );
        },
    };
};
