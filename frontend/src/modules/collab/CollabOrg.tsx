import m from "mithril";
import { $V } from "@core/values";
import { GraphBoard } from "@elements/lazyViews";
import type { GraphTools } from "@elements/GraphBoard";
import type { Collab } from "./collab";
import { collabApi, face, hue } from "./collab";
import {
    ORG_ROOT,
    memberKey,
    orgAllKeys,
    orgChain,
    orgIndex,
    orgName,
    orgParentOf,
    orgRevealKeys,
    orgRootOf,
    orgRows,
    orgDepartment,
    orgStacks,
    orgTeam,
    orgTeamScope,
    orgTitle,
    orgVisibleMembers,
    type OrgRow,
} from "./orgTree";
import { exportOrg } from "./orgExport";

export { orgName, orgTitle, orgTeam, orgParentOf, orgRootOf, orgVisibleMembers };

const T = {
    title: "Org chart",
    about: "Who is who: teams, who reports to whom, and which people are responsible for AI agents.",
    all: "All",
    people: "People",
    agents: "AI agents",
    filter: "Show",
    search: "Search people and AI agents",
    searchHint: "Search by name or title",
    badge: "AI agent",
    match: "Match",
    selected: "Selected",
    none: "Nobody matches this filter and search.",
    clear: "Clear filter and search",
    company: "Company",
    members: "members",
    loading: "Loading the org chart…",
    failed: "The org chart couldn't be loaded.",
    retry: "Try again",
    message: "Message",
    view: "View in org chart",
    team: "Team",
    accountable: "Accountable",
    reportsTo: "Reports to",
    allTeams: "All teams",
    responsibility: "Responsibility",
    close: "Close",
    more: "more",
    zoomIn: "Zoom in",
    zoomOut: "Zoom out",
    zoomGroup: "Zoom and fit",
    fit: "Fit to screen",
    expandAll: "Expand all",
    collapseAll: "Collapse all",
    export: "Export",
    exportPng: "Export PNG",
    exportPdf: "Export PDF",
    directOnly: "Direct reports only",
    noAgents: "Exclude AI agents",
    exportFailed: "The export couldn't be created. Please try again.",
    crumbs: "Reporting chain",
    companyView: "Company view",
    manager: "Go to manager",
    openProfile: "Open profile of",
    focusOn: "Show the chart from",
    results: "Search results",
    show: (n: number) => `Show ${n} ${n == 1 ? "report" : "reports"}`,
    hide: (n: number) => `Hide ${n} ${n == 1 ? "report" : "reports"}`,
    total: (n: number) => `${n} in total`,
    people_n: (n: number) => `${n} ${n == 1 ? "person" : "people"}`,
    direct: (n: number) => `${n} direct ${n == 1 ? "report" : "reports"}`,
    cardTitle: "Org chart",
    openOrg: "Open in Org chart",
    pickPerson: "View a specific person",
    pickSearch: "Search a person",
};

const myId = () => Number(($V.user.me as any)?.id ?? 0);

/** The org list is loaded once and shared by the org chart page and the profile card. */
export const orgStore = {
    list: [] as Array<Collab.OrgMember>,
    status: "idle" as "idle" | "loading" | "ready" | "failed",
    load: (force = false) => {
        if (orgStore.status == "loading" || (orgStore.status == "ready" && !force)) return;
        orgStore.status = "loading";
        collabApi
            .org()
            .then((l) => ((orgStore.list = l), (orgStore.status = "ready")))
            .catch(() => (orgStore.status = "failed"))
            .finally(() => m.redraw());
    },
    find: (id: number) => orgStore.list.find((x) => x.id == id),
};

/** A picture, or initials when there is none. */
export const OrgFace: m.Component<{ member: Collab.OrgMember; large?: boolean }> = {
    view: ({ attrs: { member: x, large } }) => (
        <span data-avatar data-large={large} style={`--h:${hue(x.name)}`} data-agent={x.kind == "agent"}>
            {face(orgName(x), x.picture)}
        </span>
    ),
};

// ---------------------------------------------------------------- profile card

const profile = { id: 0, trigger: null as HTMLElement | null };

/** Open the profile card for a person or AI agent; focus returns to `trigger` when it closes. */
export const openProfile = (id: number, trigger?: Element | null) => {
    if (!id) return;
    orgStore.load();
    profile.id = id;
    profile.trigger = (trigger as HTMLElement) ?? (document.activeElement as HTMLElement | null);
    m.redraw();
};
const closeProfile = () => {
    const t = profile.trigger;
    profile.id = 0;
    profile.trigger = null;
    m.redraw.sync();
    t && document.contains(t) && t.focus();
};
/** Re-run the route so an already open chat or org chart reads the new query. */
const go = (path: string, params: object) => m.route.set(path, params, { state: { key: Date.now() } } as any);

/** Where Tab should go to stay inside the card, or null to let the browser move focus (it stays inside). */
export const orgTrapTarget = (items: Array<HTMLElement>, active: Element | null, card: HTMLElement, back: boolean) => {
    if (!items.length) return null;
    const first = items[0],
        last = items[items.length - 1];
    // focus escaped the card, or sits on the card itself (tabindex -1): bring it to an end
    if (!active || !card.contains(active) || active == card) return back ? last : first;
    if (back && active == first) return last;
    if (!back && active == last) return first;
    return null;
};

const FOCUSABLE = 'button:not([disabled]), a[href], input, [tabindex]:not([tabindex="-1"])';

/** Mounted once in CollabIQ: renders the open profile card. */
export const ProfileCardHost: m.ClosureComponent = () => ({
    view: () => {
        const x = profile.id ? orgStore.find(profile.id) : undefined;
        if (!x) return null;
        const mates = orgStore.list.filter((y) => y.id != x.id && orgDepartment(y) == orgDepartment(x));
        const title = orgTitle(x);
        const boss = x.reportsTo ? orgStore.find(x.reportsTo) : undefined;
        // an AI agent reports to the person accountable for it
        const acc = x.kind == "agent" ? boss : undefined;
        return (
            <div data-profile-layer>
                <div data-profile-backdrop onclick={closeProfile} />
                <div
                    data-profile-card
                    role="dialog"
                    aria-modal="true"
                    aria-label={orgName(x)}
                    oncreate={({ dom }) => {
                        const home = () => (dom.querySelector<HTMLElement>("[data-profile-close]") ?? (dom as HTMLElement)).focus();
                        home();
                        // focus that escapes the card comes back
                        const back = (e: FocusEvent) => {
                            const t = e.target as Node | null;
                            t && !dom.contains(t) && home();
                        };
                        document.addEventListener("focusin", back);
                        (dom as any)._back = back;
                    }}
                    onremove={({ dom }) => document.removeEventListener("focusin", (dom as any)._back)}
                    onkeydown={(e: KeyboardEvent) => {
                        if (e.key == "Escape") return (e.preventDefault(), e.stopPropagation(), closeProfile());
                        if (e.key != "Tab") return;
                        const f = Array.from((e.currentTarget as HTMLElement).querySelectorAll<HTMLElement>(FOCUSABLE));
                        if (!f.length) return;
                        const next = orgTrapTarget(f, document.activeElement, e.currentTarget as HTMLElement, e.shiftKey);
                        next && (e.preventDefault(), next.focus());
                    }}
                    tabindex="-1"
                >
                    <button type="button" data-profile-close aria-label={T.close} onclick={closeProfile}>
                        <i class="vp:i-[solar--close-circle-linear]" />
                    </button>
                    <header>
                        {m(OrgFace, { member: x, large: true })}
                        <div>
                            <h3>{orgName(x)}</h3>
                            {title && <p>{title}</p>}
                            <p data-profile-team>
                                {T.team}: {orgDepartment(x)}
                            </p>
                            {boss && !acc && (
                                <p data-profile-boss>
                                    {T.reportsTo}: {orgName(boss)}
                                </p>
                            )}
                            {acc && (
                                <p data-profile-accountable>
                                    {T.accountable}: {orgName(acc)}
                                </p>
                            )}
                            {x.kind == "agent" && <b data-agent-badge>{T.badge}</b>}
                        </div>
                    </header>
                    {x.kind == "agent" && x.description && (
                        <section data-profile-about>
                            <small>{T.responsibility}</small>
                            {/* plain text on purpose: never HTML or markdown */}
                            <p>{String(x.description)}</p>
                        </section>
                    )}
                    {mates.length > 0 && (
                        <section data-profile-mates>
                            <small>
                                {T.team} · {orgDepartment(x)}
                            </small>
                            <ul>
                                {mates.slice(0, 12).map((y) => (
                                    <li key={y.id}>
                                        <button
                                            type="button"
                                            onclick={() => {
                                                profile.id = y.id;
                                                m.redraw.sync();
                                                document.querySelector<HTMLElement>("[data-profile-close]")?.focus();
                                            }}
                                        >
                                            {m(OrgFace, { member: y })}
                                            <span>{orgName(y)}</span>
                                            {y.kind == "agent" && <em>{T.badge}</em>}
                                        </button>
                                    </li>
                                ))}
                            </ul>
                            {mates.length > 12 && (
                                <a
                                    href="/collab/org"
                                    onclick={(e: Event) => {
                                        e.preventDefault();
                                        closeProfile();
                                        go("/collab/org", { focus: x.id });
                                    }}
                                >
                                    +{mates.length - 12} {T.more}
                                </a>
                            )}
                        </section>
                    )}
                    <footer>
                        {x.id != myId() && (
                            <button
                                type="button"
                                data-primary
                                onclick={() => {
                                    profile.id = 0;
                                    go("/collab/chat", { with: x.id });
                                }}
                            >
                                <i class="vp:i-[solar--chat-round-dots-bold-duotone]" /> {T.message}
                            </button>
                        )}
                        <button
                            type="button"
                            onclick={() => {
                                profile.id = 0;
                                go("/collab/org", { focus: x.id });
                            }}
                        >
                            <i class="vp:i-[solar--structure-linear]" /> {T.view}
                        </button>
                    </footer>
                </div>
            </div>
        );
    },
});

// ---------------------------------------------------------------- chat card (/orgchart)

/** Compact org chart card posted by `/orgchart`: top level with counts, a link to the page and a person picker. */
export const OrgChatCard: m.ClosureComponent = () => {
    const st = { pick: false, q: "" };
    return {
        oninit: () => orgStore.load(),
        view: () => {
            const ready = orgStore.status == "ready",
                idx = ready ? orgIndex(orgStore.list) : null,
                q = st.q.trim().toLowerCase(),
                hits = ready
                    ? orgStore.list.filter((x) => !q || `${orgName(x)} ${orgTitle(x)}`.toLowerCase().includes(q)).slice(0, 6)
                    : [];
            return (
                <div data-org-card role="group" aria-label={T.cardTitle}>
                    <b>
                        <i class="vp:i-[solar--structure-linear]" aria-hidden="true" /> {T.cardTitle}
                    </b>
                    {idx && (
                        <>
                            <small>
                                {orgStore.list.length} {T.members} · {orgStore.list.filter((x) => x.kind == "agent").length} {T.agents}
                            </small>
                            <ul>
                                {idx.teams.slice(0, 6).map((t) => (
                                    <li key={t}>
                                        {t} <em>{idx.teamTotal.get(t)}</em>
                                    </li>
                                ))}
                                {idx.teams.length > 6 && (
                                    <li>
                                        +{idx.teams.length - 6} {T.more}
                                    </li>
                                )}
                            </ul>
                        </>
                    )}
                    {orgStore.status == "failed" && <small role="alert">{T.failed}</small>}
                    <div data-org-card-actions>
                        <button type="button" data-primary onclick={() => go("/collab/org", {})}>
                            {T.openOrg}
                        </button>
                        <button type="button" aria-expanded={st.pick ? "true" : "false"} onclick={() => (st.pick = !st.pick)}>
                            {T.pickPerson}
                        </button>
                    </div>
                    {st.pick && (
                        <div
                            data-org-pick
                            onkeydown={(e: KeyboardEvent) => {
                                // never return false here: Mithril turns that into preventDefault and typing, Tab and Enter stop working
                                if (e.key == "Escape") (st.pick = false), e.stopPropagation();
                            }}
                        >
                            <input
                                type="search"
                                aria-label={T.pickSearch}
                                placeholder={T.searchHint}
                                value={st.q}
                                oninput={(e: Event) => (st.q = (e.target as HTMLInputElement).value)}
                                oncreate={({ dom }) => (dom as HTMLElement).focus()}
                            />
                            <ul aria-label={T.results}>
                                {hits.map((x) => (
                                    <li key={x.id}>
                                        <button type="button" onclick={() => go("/collab/org", { focus: x.id })}>
                                            {m(OrgFace, { member: x })}
                                            <span>{orgName(x)}</span>
                                            {x.kind == "agent" && <em>{T.badge}</em>}
                                        </button>
                                    </li>
                                ))}
                            </ul>
                        </div>
                    )}
                </div>
            );
        },
    };
};

// ---------------------------------------------------------------- org chart

const edge = (a: string, b: string) => `${a}${$V.separator}${b}`;

export const CollabOrg: m.ClosureComponent = () => {
    const s = {
        filter: "all" as "all" | "people" | "agents",
        query: "",
        team: "",
        expanded: new Set<string>(),
        root: 0,
        focus: 0,
        exportOpen: false,
        direct: false,
        noAgents: false,
        busy: false,
        error: "",
        init: false,
    };
    let tools: GraphTools | undefined;
    /** member key → id of the column node it is drawn in (leaf reports are stacked) */
    let stackOf = new Map<string, string>();
    const phone = window.matchMedia("(max-width: 640px)");
    const onPhone = () => (m.redraw.sync(), relayout());
    phone.addEventListener?.("change", onPhone);

    const isMatch = (x: Collab.OrgMember) => {
        const f = s.filter == "all" || (s.filter == "agents") == (x.kind == "agent");
        const q = s.query.trim().toLowerCase();
        return f && (!s.team || orgDepartment(x) == s.team) && (!q || `${orgName(x)} ${orgTitle(x)}`.toLowerCase().includes(q));
    };
    const narrowed = () => s.filter != "all" || s.query.trim() != "" || s.team != "";

    /** Right-angle connectors: the shared board draws curves, so redraw its paths as elbows. */
    const elbows = () =>
        document.querySelectorAll<SVGPathElement>("[data-org-board] [data-graph-links] path").forEach((p) => {
            const n = p.getAttribute("d")?.match(/-?\d+(?:\.\d+)?(?:e-?\d+)?/gi)?.map(Number);
            if (!n || n.length < 4) return;
            const [x1, y1] = n as [number, number],
                x2 = n[n.length - 2]!,
                y2 = n[n.length - 1]!;
            // siblings share one horizontal bus a fixed step under the parent, so lines never cross cards
            p.setAttribute("d", `M ${x1} ${y1} V ${Math.min(y1 + 20, (y1 + y2) / 2)} H ${x2} V ${y2}`);
        });
    /** Lay out again and fit the whole visible tree in the board; with an anchor the clicked card stays put, then the view eases to fit. */
    const relayout = async (anchor?: string, readable = false) => {
        m.redraw.sync();
        await tools?.draw(anchor);
        elbows();
        // the clicked card stayed put while the layout changed; now ease to a view that holds the whole tree,
        // or (a department just opened) to that department at full size so the names on its cards can be read
        if (anchor) readable ? await tools?.move(anchor) : await tools?.fit();
    };
    const toggle = (key: string) => {
        const opening = !s.expanded.has(key);
        opening ? s.expanded.add(key) : s.expanded.delete(key);
        relayout(key, opening && key.startsWith("team:"));
    };
    /** Open every manager above a member (and their team) so the card is drawn. */
    const reveal = (id: number) => {
        orgRevealKeys(orgStore.list, id).forEach((k) => s.expanded.add(k));
        if (s.root && !orgChain(orgStore.list, id).some((x) => x.id == s.root)) s.root = 0;
    };
    const focusOn = (id: number) => {
        s.root = id;
        s.focus = 0;
        s.expanded.add(memberKey(id));
        relayout();
    };
    const companyView = () => ((s.root = 0), relayout());
    const pick = async (id: number) => {
        reveal(id);
        s.focus = id;
        s.query = "";
        await relayout();
        // a leaf sits in a tall column: centre on the card itself, not the column
        const column = stackOf.get(memberKey(id));
        await tools?.move(column ?? memberKey(id), column ? "[data-focus]" : undefined);
    };
    const applyFocus = () => {
        const id = Number(m.route.param("focus") || 0);
        if (!id || !orgStore.find(id)) return;
        pick(id);
    };
    const expandAll = () => {
        orgAllKeys(orgStore.list).forEach((k) => s.expanded.add(k));
        relayout();
    };
    const collapseAll = () => {
        s.expanded.clear();
        s.root && s.expanded.add(memberKey(s.root));
        relayout();
    };
    const runExport = async (format: "png" | "pdf") => {
        s.busy = true;
        s.error = "";
        m.redraw();
        try {
            await exportOrg(
                orgRows(orgStore.list, { root: s.root, expanded: s.expanded, excludeAgents: s.noAgents, team: s.team || undefined, directOnly: s.direct }),
                format,
            );
        } catch {
            s.error = T.exportFailed;
        } finally {
            s.busy = false;
            m.redraw();
        }
    };

    const anchors = (id: string) => [<span data-anchor-tail={id} />, <span data-anchor-head={id} />];
    const reportsToggle = (r: OrgRow) => {
        if (r.direct <= 0) return false;
        // N is the cards directly under this one in the drawn tree; a department already shows its total as "N people"
        const isTeam = r.kind == "team",
            label = r.open ? T.hide(r.direct) : T.show(r.direct);
        return (
            <div data-org-more>
                <button
                    type="button"
                    aria-expanded={r.open ? "true" : "false"}
                    aria-label={`${label}, ${r.label}`}
                    onclick={(e: Event) => ((e as any).redraw = false, toggle(r.key))}
                >
                    <i class={r.open ? "vp:i-[solar--alt-arrow-down-linear]" : "vp:i-[solar--alt-arrow-right-linear]"} aria-hidden="true" />
                    {label}
                </button>
                {!isTeam && r.total != r.direct && <small>{T.total(r.total)}</small>}
            </div>
        );
    };

    const model = () => {
        const rows = orgRows(orgStore.list, { root: s.root, expanded: s.expanded, team: s.team || undefined }),
            map = new Map(orgStore.list.map((x) => [x.id, x])),
            narrow = narrowed(),
            nodes: NonNullable<GraphBoard["nodes"]> = [],
            edges: Array<string> = [];
        const stacks = orgStacks(rows);
        stackOf = new Map();
        stacks.forEach((leaves, parent) => leaves.forEach((l) => stackOf.set(l.key, `stack:${parent}`)));
        rows.forEach((r) => {
            const st = stackOf.get(r.key);
            if (st) {
                // leaf reports of one manager: one column node under the manager, drawn once
                const leaves = stacks.get(r.parent!)!;
                if (leaves[0]!.key == r.key) {
                    edges.push(edge(r.parent!, st));
                    const cols = Math.ceil(leaves.length / 8); // at most 8 cards tall, then a second column
                    nodes.push({
                        id: st,
                        element: (
                            <div data-org-stack style={`--rows:${Math.ceil(leaves.length / cols)}`}>
                                <small data-org-stack-label>{T.direct(leaves.length)}</small>
                                {leaves.map((l) => memberCard(l, narrow, map, true))}
                                {anchors(st)}
                            </div>
                        ),
                    });
                }
                return;
            }
            r.parent && edges.push(edge(r.parent, r.key));
            if (r.kind == "company")
                return nodes.push({
                    id: r.key,
                    isBase: true,
                    element: (
                        <div data-org-node="root" data-fade={narrow}>
                            <b>{T.company}</b>
                            <small>
                                {r.total} {T.members}
                            </small>
                            {anchors(r.key)}
                        </div>
                    ),
                });
            if (r.kind == "team")
                return nodes.push({
                    id: r.key,
                    element: (
                        <div data-org-node="team" data-fade={narrow && !!s.team && s.team != r.label}>
                            <div data-org-top>
                                <b>{r.label}</b>
                                <small data-team-size>{T.people_n(r.total)}</small>
                            </div>
                            {reportsToggle(r)}
                            {anchors(r.key)}
                        </div>
                    ),
                });
            nodes.push({ id: r.key, isBase: r.depth == 0, element: memberCard(r, narrow, map, false) });
        });
        return { nodes, edges };
    };

    /** One person or AI agent card; `compact` cards sit in a stacked column and carry no anchors of their own. */
    const memberCard = (r: OrgRow, narrow: boolean, map: Map<number, Collab.OrgMember>, compact: boolean) => {
        const x = r.member!,
            isHit = narrow && isMatch(x),
            title = orgTitle(x),
            boss = r.depth == 0 && !compact ? orgParentOf(x, map) : null,
            acc = x.kind == "agent" && x.reportsTo ? map.get(x.reportsTo) : undefined,
            dept = orgDepartment(x);
        return (
            <div
                data-org-node="member"
                data-kind={x.kind}
                data-compact={compact ? "true" : undefined}
                data-fade={narrow && !isHit}
                data-hit={isHit}
                data-focus={s.focus == x.id}
            >
                {boss != null && (
                    <button
                        type="button"
                        data-org-up
                        aria-label={`${T.manager}: ${orgName(map.get(boss)!)}`}
                        onclick={(e: Event) => ((e as any).redraw = false, focusOn(boss))}
                    >
                        <i class="vp:i-[solar--arrow-up-linear]" aria-hidden="true" />
                    </button>
                )}
                <div data-org-top>
                    <button
                        type="button"
                        data-org-pic
                        aria-label={`${T.openProfile} ${orgName(x)}`}
                        onclick={(e: Event) => ((e as any).redraw = false, openProfile(x.id, e.currentTarget as Element))}
                    >
                        {m(OrgFace, { member: x })}
                    </button>
                    <span data-org-text>
                        <button
                            type="button"
                            data-org-name
                            aria-label={`${T.focusOn} ${orgName(x)}`}
                            onclick={(e: Event) => ((e as any).redraw = false, focusOn(x.id))}
                        >
                            {orgName(x)}
                        </button>
                        {title && <small>{title}</small>}
                        {!compact && dept != title && <em data-chip>{dept}</em>}
                        {x.kind == "agent" && <em data-agent-badge>{T.badge}</em>}
                        {acc && (
                            <small data-org-accountable>
                                {T.accountable}: {orgName(acc)}
                            </small>
                        )}
                        {isHit && <em data-marker>{T.match}</em>}
                        {s.focus == x.id && <em data-marker>{T.selected}</em>}
                    </span>
                    {r.direct > 0 && (
                        <em data-count>
                            <span aria-hidden="true">{r.direct}</span>
                            <span class="vp:sr-only">{T.direct(r.direct)}</span>
                        </em>
                    )}
                </div>
                {reportsToggle(r)}
                {!compact && anchors(r.key)}
            </div>
        );
    };

    const zoomButtons = () => [
        { name: T.zoomIn, icon: "vp:i-[solar--magnifer-zoom-in-linear]", run: () => tools?.zoom(0.1) },
        { name: T.zoomOut, icon: "vp:i-[solar--magnifer-zoom-out-linear]", run: () => tools?.zoom(-0.1) },
        { name: T.fit, icon: "vp:i-[solar--maximize-square-linear]", run: () => relayout() },
    ];

    /** Pinch to zoom on touch screens (the shared board pans by drag and zooms by its buttons). */
    const touches = new Map<number, { x: number; y: number }>();
    let pinch = 0;
    const gap = () => {
        const [a, b] = Array.from(touches.values());
        return Math.hypot(a!.x - b!.x, a!.y - b!.y);
    };
    const pinchEvents = {
        onpointerdown: (e: PointerEvent) => {
            (e as any).redraw = false;
            if (e.pointerType != "touch") return;
            touches.set(e.pointerId, { x: e.clientX, y: e.clientY });
            pinch = touches.size == 2 ? gap() : 0;
        },
        onpointermove: (e: PointerEvent) => {
            (e as any).redraw = false;
            if (!touches.has(e.pointerId)) return;
            touches.set(e.pointerId, { x: e.clientX, y: e.clientY });
            if (touches.size != 2) return;
            const now = gap();
            if (Math.abs(now - pinch) < 14) return;
            tools?.zoom(now > pinch ? 0.1 : -0.1);
            pinch = now;
        },
        onpointerup: (e: PointerEvent) => ((e as any).redraw = false, touches.delete(e.pointerId), (pinch = 0)),
    };

    return {
        oninit: () => orgStore.load(true),
        onremove: () => phone.removeEventListener?.("change", onPhone),
        view: () => {
            const ready = orgStore.status == "ready";
            // condensed on open: the company and its department nodes only
            if (ready && !s.init) s.init = true;
            const { nodes, edges } = ready ? model() : { nodes: [], edges: [] },
                empty = ready && narrowed() && !orgStore.list.some(isMatch),
                teams = ready ? orgIndex(orgStore.list).teams : [],
                results = ready && s.query.trim() ? orgStore.list.filter(isMatch).slice(0, 8) : [],
                chain = ready && s.root ? orgChain(orgStore.list, s.root) : [];
            return (
                <div data-collab-app="org" data-org>
                    <header data-app-head>
                        <div>
                            <h2>{T.title}</h2>
                            <p data-org-about>{T.about}</p>
                        </div>
                        <div data-app-actions>
                            <div role="group" aria-label={T.filter} data-org-filter>
                                {(
                                    [
                                        ["all", T.all],
                                        ["people", T.people],
                                        ["agents", T.agents],
                                    ] as const
                                ).map(([k, name]) => (
                                    <button
                                        type="button"
                                        data-filter={k}
                                        aria-pressed={s.filter == k ? "true" : "false"}
                                        data-active={s.filter == k}
                                        onclick={() => ((s.filter = k), relayout())}
                                    >
                                        {s.filter == k && <i class="vp:i-[solar--check-read-linear]" />} {name}
                                    </button>
                                ))}
                            </div>
                            <label data-org-team-filter>
                                <span>{T.team}</span>
                                <select
                                    data-org-team
                                    value={s.team}
                                    onchange={(e: Event) => {
                                        s.team = (e.target as HTMLSelectElement).value;
                                        // show the whole chosen department: open every node of the scoped chart
                                        s.team && orgAllKeys(orgTeamScope(orgStore.list, s.team)).forEach((k) => s.expanded.add(k));
                                        relayout();
                                    }}
                                >
                                    <option value="" selected={s.team == ""}>
                                        {T.allTeams}
                                    </option>
                                    {teams.map((t) => (
                                        <option value={t} selected={s.team == t}>
                                            {t}
                                        </option>
                                    ))}
                                </select>
                            </label>
                            <div data-org-search>
                                <label data-mail-search>
                                    <i class="vp:i-[solar--magnifer-linear]" />
                                    <input
                                        type="search"
                                        aria-label={T.search}
                                        placeholder={T.searchHint}
                                        value={s.query}
                                        oninput={(e: Event) => ((s.query = (e.target as HTMLInputElement).value), relayout())}
                                    />
                                </label>
                                {results.length > 0 && (
                                    <ul data-org-results aria-label={T.results}>
                                        {results.map((x) => (
                                            <li key={x.id}>
                                                <button type="button" onclick={() => pick(x.id)}>
                                                    {m(OrgFace, { member: x })}
                                                    <span>
                                                        {orgName(x)}
                                                        <small>{orgTitle(x)}</small>
                                                    </span>
                                                    {x.kind == "agent" && <em data-agent-badge>{T.badge}</em>}
                                                </button>
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </div>
                            <button type="button" data-org-expand-all onclick={expandAll}>
                                {T.expandAll}
                            </button>
                            <button type="button" data-org-collapse-all onclick={collapseAll}>
                                {T.collapseAll}
                            </button>
                            <div data-org-export>
                                <button
                                    type="button"
                                    data-org-export-toggle
                                    aria-expanded={s.exportOpen ? "true" : "false"}
                                    onclick={() => (s.exportOpen = !s.exportOpen)}
                                >
                                    <i class="vp:i-[solar--download-minimalistic-linear]" aria-hidden="true" /> {T.export}
                                </button>
                                {s.exportOpen && (
                                    <div data-org-export-panel role="group" aria-label={T.export} onkeydown={(e: KeyboardEvent) => void (e.key == "Escape" && (s.exportOpen = false))}>
                                        <label>
                                            <input type="checkbox" checked={s.direct} onchange={(e: Event) => (s.direct = (e.target as HTMLInputElement).checked)} /> {T.directOnly}
                                        </label>
                                        <label>
                                            <input type="checkbox" checked={s.noAgents} onchange={(e: Event) => (s.noAgents = (e.target as HTMLInputElement).checked)} /> {T.noAgents}
                                        </label>
                                        <div>
                                            <button type="button" data-org-export-png disabled={s.busy} onclick={() => runExport("png")}>
                                                {T.exportPng}
                                            </button>
                                            <button type="button" data-org-export-pdf disabled={s.busy} onclick={() => runExport("pdf")}>
                                                {T.exportPdf}
                                            </button>
                                        </div>
                                        {s.error && <p role="alert">{s.error}</p>}
                                    </div>
                                )}
                            </div>
                        </div>
                    </header>
                    {chain.length > 0 && (
                        <nav data-org-crumbs aria-label={T.crumbs}>
                            <button type="button" onclick={companyView}>
                                {T.company}
                            </button>
                            {chain.map((x, i) => (
                                <>
                                    <i class="vp:i-[solar--alt-arrow-right-linear]" aria-hidden="true" />
                                    {i == chain.length - 1 ? (
                                        <b aria-current="page">{orgName(x)}</b>
                                    ) : (
                                        <button type="button" onclick={() => focusOn(x.id)}>
                                            {orgName(x)}
                                        </button>
                                    )}
                                </>
                            ))}
                            <button type="button" data-org-company-view onclick={companyView}>
                                {T.companyView}
                            </button>
                        </nav>
                    )}
                    {orgStore.status == "failed" ? (
                        <div data-collab-empty role="alert">
                            <p>{T.failed}</p>
                            <button type="button" onclick={() => orgStore.load(true)}>
                                {T.retry}
                            </button>
                        </div>
                    ) : !ready ? (
                        <div data-collab-empty aria-busy="true">
                            <p>{T.loading}</p>
                        </div>
                    ) : (
                        <section data-org-board {...pinchEvents} onpointercancel={pinchEvents.onpointerup}>
                            {empty && (
                                <div data-org-empty role="status">
                                    <span>{T.none}</span>
                                    <button
                                        type="button"
                                        onclick={() => ((s.filter = "all"), (s.query = ""), (s.team = ""), relayout())}
                                    >
                                        {T.clear}
                                    </button>
                                </div>
                            )}
                            {m(GraphBoard, {
                                nodes,
                                edges,
                                links: edges.map((id) => ({ id })),
                                fitScale: true,
                                // a fit always holds the whole tree; the floor is low so even a big company fits
                                fitFloor: 0.08,
                                resize: "fit",
                                direction: "TB",
                                gaps: phone.matches ? { x: 1.5, y: 0.75 } : { x: 2, y: 1 },
                                curvature: 0.5,
                                onMount: (t) => {
                                    tools = t;
                                    elbows();
                                    applyFocus();
                                },
                            })}
                            <div data-org-zoom role="group" aria-label={T.zoomGroup}>
                                {zoomButtons().map((b) => (
                                    <button
                                        type="button"
                                        aria-label={b.name}
                                        title={b.name}
                                        onclick={(e: Event) => ((e as any).redraw = false, b.run())}
                                    >
                                        <i class={b.icon} aria-hidden="true" />
                                    </button>
                                ))}
                            </div>
                        </section>
                    )}
                </div>
            );
        },
    };
};

export { ORG_ROOT };
