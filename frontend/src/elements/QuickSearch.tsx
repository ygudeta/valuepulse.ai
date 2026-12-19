import m from "mithril";
import { safeHtml } from "@core/html";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";
import { helpHref, searchDocs } from "@modules/help/helpDocs";

/**
 * ⌘K / Ctrl K: one search box for everything a person can open, on the same engine as enterprise search (stemming,
 * typo correction, permissions, relevance ranking): data products, dashboards, KPIs, tables, concepts, saved queries
 * and documents, plus their own chats and workflows. Results come grouped; chips narrow to one kind. Keyboard:
 * ↑/↓ move, Enter opens, ⌘/Ctrl Enter asks PulseIQ, Tab cycles the kinds, Esc closes. Empty box: recently opened.
 */

type Item = {
    kind: string;
    id: string;
    name: string;
    subtitle?: string;
    snippet?: string;
    route?: string;
    open?: string;
    tab?: string;
    group: string;
};
type Group = { key: string; title: string; items: Array<Item> };

const GROUPS: Array<[string, string, string]> = [
    ["work", "Work", "vp:i-[solar--checklist-minimalistic-linear]"],
    ["products", $L.l006, "vp:i-[hugeicons--package]"],
    ["dashboards", "Dashboards", "vp:i-[hugeicons--dashboard-square-01]"],
    ["kpis", "KPIs", "vp:i-[hugeicons--analytics-01]"],
    ["tables", "Tables", "vp:i-[hugeicons--table-01]"],
    ["concepts", "Concepts", "vp:i-[hugeicons--hierarchy-square-01]"],
    ["queries", $L.l149, "vp:i-[hugeicons--code-square]"],
    ["files", "Documents", "vp:i-[hugeicons--file-01]"],
    ["places", "Folders & wiki spaces", "vp:i-[hugeicons--folder-01]"],
    ["scenarios", "DecisionIQ scenarios", "vp:i-[hugeicons--chart-relationship]"],
    ["connections", "Connections", "vp:i-[hugeicons--database-01]"],
    ["collab", "Meetings & channels", "vp:i-[hugeicons--calendar-03]"],
    ["messages", "Chat messages", "vp:i-[hugeicons--message-01]"],
    ["mail", "Email", "vp:i-[hugeicons--mail-01]"],
    ["people", "People", "vp:i-[hugeicons--user]"],
    ["chats", $L.l5574, "vp:i-[hugeicons--bubble-chat]"],
    ["workflows", $L.l5575, "vp:i-[hugeicons--workflow-square-01]"],
    ["docs", $L.l6559, "vp:i-[solar--book-2-linear]"],
];
const KIND_ICON: Record<string, string> = {
    recording: "vp:i-[hugeicons--video-01]",
    channel: "vp:i-[hugeicons--message-multiple-01]",
    spreadsheet: "vp:i-[hugeicons--xls-01]",
    presentation: "vp:i-[hugeicons--ppt-01]",
    pdf: "vp:i-[hugeicons--pdf-01]",
    folder: "vp:i-[hugeicons--folder-01]",
    wikispace: "vp:i-[hugeicons--book-open-01]",
    wiki: "vp:i-[hugeicons--note-01]",
    meeting: "vp:i-[hugeicons--calendar-03]",
};
const iconOf = (group: string) => GROUPS.find((g) => g[0] == group)?.[2] ?? "vp:i-[hugeicons--search-01]";

const RECENT_KEY = "vp_palette_recent";
const recents = (): Array<Item> => {
    try {
        const list = JSON.parse(localStorage.getItem(RECENT_KEY) || "[]");
        return Array.isArray(list) ? list.slice(0, 8) : [];
    } catch {
        return [];
    }
};
const remember = (it: Item) => {
    try {
        localStorage.setItem(RECENT_KEY, JSON.stringify([it, ...recents().filter((x) => !(x.group == it.group && x.id == it.id))].slice(0, 8)));
    } catch {}
};

const props = { _screen: { id: $U.random.id() } };
const close = () => $U.dialog.close(props);

const openItem = async (it: Item) => {
    remember(it);
    close();
    if (it.group == "chats") return window.location.assign(`/?thread=${encodeURIComponent(it.id)}`);
    const entity = { id: it.id, name: it.name } as any;
    if (it.group == "workflows") {
        const { WorkflowRecords } = await import("@modules/workflows/WorkflowRecords");
        return $U.dialog.open(WorkflowRecords as any, { entity, tab: "details" } as any);
    }
    if (it.open == "product") {
        const { ProductRecords } = await import("@modules/products/ProductRecords");
        return $U.dialog.open(ProductRecords as any, { entity, tab: (it.tab as any) || "details" } as any);
    }
    if (it.open == "connection") {
        const { ConnectionRecords } = await import("@modules/connections/ConnectionRecords");
        return $U.dialog.open(ConnectionRecords as any, { entity, tab: "details" } as any);
    }
    if (it.open == "repository") {
        const { RepositoryRecords } = await import("@modules/repositories/RepositoryRecords");
        return $U.dialog.open(RepositoryRecords as any, { entity, tab: (it.tab as any) || "details" } as any);
    }
    if (it.route) it.route.startsWith("http") ? window.open(it.route, "_blank") : m.route.set(it.route);
};

const askPulseIq = (text: string) => {
    close();
    window.location.assign(`/?ask=${encodeURIComponent(text.trim())}`);
};

export const QuickSearch: m.ClosureComponent = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "medium";
    const canChats = () => $U.auth.can($A.permissions.threadsList, $A.scopes.threads),
        canFlows = () => $U.auth.can($A.permissions.workflowsList, $A.scopes.workflows);
    let query = "",
        filter = "all",
        groups: Array<Group> = [],
        corrected: { shown: string; typed: string } | null = null,
        loading = false,
        active = 0,
        seq = 0,
        timer: any;

    const listOf = (r: any) => (Array.isArray(r) ? r : (r?.data ?? []));
    // before anything is typed: what's there to open (360 products first, dashboards most viewed first)
    let browse: Array<Group> = [];
    (async () => {
        const get = (url: string) => $U.http.query<any>({ url, background: true } as any).catch(() => null);
        const [products, boards] = await Promise.all([
            $U.auth.can($A.permissions.productsList, $A.scopes.products) ? get(`${$V.api.endpoints.products.collection}?limit=60`) : null,
            $U.auth.can($A.permissions.biBoardsList, $A.scopes.bi) ? get(`${$V.api.endpoints.bi.collection}?limit=40`) : null,
        ]);
        const p = listOf(products)
            .filter((x: any) => x.status != "deleted")
            .sort((a: any, b: any) => (b.kit == "360" ? 1 : 0) - (a.kit == "360" ? 1 : 0))
            .slice(0, 5)
            .map((x: any) => ({ kind: "product", id: String(x.id), name: x.name, subtitle: x.kit == "360" ? "Data product · 360" : "Data product", open: "product", group: "products" }));
        const b = listOf(boards)
            .sort((x: any, y: any) => (y.viewed ?? 0) - (x.viewed ?? 0))
            .slice(0, 5)
            .map((x: any) => ({ kind: "dashboard", id: String(x.id), name: x.name, subtitle: "Dashboard", route: `/bi/${x.id}`, group: "dashboards" }));
        browse = [
            ...(p.length ? [{ key: "products", title: $L.l006, items: p }] : []),
            ...(b.length ? [{ key: "dashboards", title: "Dashboards", items: b }] : []),
        ];
        m.redraw();
    })();
    const run = async () => {
        const q = query.trim(),
            mine = ++seq;
        if (!q) {
            groups = [];
            corrected = null;
            loading = false;
            return m.redraw();
        }
        loading = true;
        m.redraw();
        const get = (url: string, params?: any) => $U.http.query<any>({ url, params, background: true } as any).catch(() => null);
        const [work, everything, chats, flows, docs] = await Promise.all([
            // work items by key, title, description or comments; empty for someone without work access
            get(`/work-tracker/search?q=${encodeURIComponent(q)}`),
            get(`/search/everything?q=${encodeURIComponent(q)}&rerank=off`),
            canChats() ? get($V.api.endpoints.threads.collection, { search: q, limit: 5 }) : null,
            canFlows() ? get($V.api.endpoints.workflows.collection, { search: q, limit: 5 }) : null,
            // the user guide shipped with the app (searched in the browser, no API call)
            searchDocs(q, 5).catch(() => []),
        ]);
        if (mine != seq) return; // a newer search is on its way
        const next: Array<Group> = [];
        const workItems = listOf(work).map((i: any) => ({ kind: "work", id: String(i.id), name: `${i.key} ${i.title}`, subtitle: ["Work", i.projectName, i.assignee?.name].filter(Boolean).join(" · "), route: `/workiq/work?project=${i.projectId}&item=${i.key}`, group: "work" }));
        if (workItems.length) next.push({ key: "work", title: "Work", items: workItems });
        for (const g of everything?.groups ?? [])
            next.push({
                key: g.key,
                title: GROUPS.find((x) => x[0] == g.key)?.[1] ?? g.title,
                items: g.hits.map((h: any) => ({ kind: h.kind, id: String(h.id), name: h.name, subtitle: h.subtitle, snippet: h.snippet, route: h.route, open: h.open, tab: h.tab, group: g.key })),
            });
        const chatItems = listOf(chats).slice(0, 5).map((t: any) => ({ kind: "chat", id: String(t.id), name: t.name || t.title || t.query || "Chat", subtitle: $L.l5574, group: "chats" }));
        if (chatItems.length) next.push({ key: "chats", title: $L.l5574, items: chatItems });
        const flowItems = listOf(flows).slice(0, 5).map((w: any) => ({ kind: "workflow", id: String(w.id), name: w.initiative || w.name || "Workflow", subtitle: ["Workflow", w.type == "access" ? "access request" : w.type, w.status, w.product?.name].filter(Boolean).join(" · "), group: "workflows" }));
        if (flowItems.length) next.push({ key: "workflows", title: $L.l5575, items: flowItems });
        const docItems = docs.map((d) => ({ kind: "doc", id: d.id, name: d.title, subtitle: [$L.l6559, d.group].filter(Boolean).join(" · "), snippet: d.snippet, route: helpHref(d.id), group: "docs" }));
        if (docItems.length) next.push({ key: "docs", title: $L.l6559, items: docItems });
        groups = next;
        corrected = everything?.correctedFrom ? { shown: everything.display, typed: everything.correctedFrom } : null;
        if (filter != "all" && !groups.some((g) => g.key == filter)) filter = "all";
        active = 0;
        loading = false;
        m.redraw();
    };
    const visible = (): Array<Group> =>
        !query.trim()
            ? [...(recents().length ? [{ key: "recent", title: $L.l5581, items: recents().slice(0, 5) }] : []), ...browse]
            : filter == "all"
              ? groups.map((g) => ({ ...g, items: g.items.slice(0, 4) }))
              : groups.filter((g) => g.key == filter);
    const flat = () => visible().flatMap((g) => g.items);
    const choose = (index: number) => {
        const items = flat();
        if (index < items.length) openItem(items[index]);
        else if (query.trim()) askPulseIq(query);
    };
    const keys = (e: KeyboardEvent) => {
        const count = flat().length + (query.trim() ? 1 : 0);
        if (e.key == "ArrowDown") (e.preventDefault(), (active = Math.min(count - 1, active + 1)));
        else if (e.key == "ArrowUp") (e.preventDefault(), (active = Math.max(0, active - 1)));
        else if (e.key == "Enter") {
            e.preventDefault();
            if ((e.metaKey || e.ctrlKey) && query.trim()) askPulseIq(query);
            else choose(active);
        } else if (e.key == "Tab" && groups.length) {
            e.preventDefault();
            const order = ["all", ...groups.map((g) => g.key)];
            filter = order[(order.indexOf(filter) + (e.shiftKey ? order.length - 1 : 1)) % order.length];
            active = 0;
        }
    };

    return {
        view: () => {
            const vis = visible();
            let index = -1;
            const total = groups.reduce((n, g) => n + g.items.length, 0);
            return (
                <article class="QuickSearch" data-palette>
                    <header>
                        <div data-palette-input>
                            <i class={loading ? $A.icons.ui.spinnerRing : $A.icons.ui.searchLens} />
                            <input
                                value={query}
                                placeholder={$L.l5572}
                                oncreate={({ dom }) => (dom as HTMLInputElement).focus()}
                                oninput={(e: Event) => {
                                    query = (e.target as HTMLInputElement).value;
                                    clearTimeout(timer);
                                    timer = setTimeout(run, 180);
                                }}
                                onkeydown={keys}
                            />
                            {m(DialogControls, { dialog: attrs })}
                        </div>
                        {query.trim() && groups.length > 1 && (
                            <nav data-palette-filters>
                                {[["all", $L.l5573, total] as const, ...groups.map((g) => [g.key, g.title, g.items.length] as const)].map(([key, title, n]) => (
                                    <button type="button" data-active={filter == key} onclick={() => ((filter = key), (active = 0))}>
                                        {title} <small>{n}</small>
                                    </button>
                                ))}
                            </nav>
                        )}
                        {corrected && (
                            <p data-palette-corrected>
                                {$L.l5583.replace("%s", corrected.shown)} · <small>{$L.l5584.replace("%s", corrected.typed)}</small>
                            </p>
                        )}
                    </header>
                    <section data-palette-results>
                        {!query.trim() && !vis.length && <p data-palette-hint>{$L.l5585}</p>}
                        {vis.map((g) => (
                            <div data-palette-group={g.key}>
                                <h6>{g.title}</h6>
                                <ul>
                                    {g.items.map((it) => {
                                        const i = ++index;
                                        return (
                                            <li>
                                                <button
                                                    type="button"
                                                    data-palette-item
                                                    data-active={i == active}
                                                    onmousemove={() => i != active && (active = i)}
                                                    onclick={() => openItem(it)}
                                                >
                                                    <i class={KIND_ICON[it.kind] ?? iconOf(it.group)} />
                                                    <span>
                                                        <b>{it.name}</b>
                                                        {it.subtitle && <small>{it.subtitle}</small>}
                                                        {it.snippet && query.trim() && <em>{m.trust(safeHtml(it.snippet))}</em>}
                                                    </span>
                                                </button>
                                            </li>
                                        );
                                    })}
                                </ul>
                            </div>
                        ))}
                        {query.trim() && !loading && !groups.length && <p data-palette-hint>{$L.l5582}</p>}
                        {query.trim() && (
                            <button
                                type="button"
                                data-palette-item
                                data-palette-ask
                                data-active={active == flat().length}
                                onmousemove={() => (active = flat().length)}
                                onclick={() => askPulseIq(query)}
                            >
                                <i class="vp:i-[hugeicons--ai-chat-02]" />
                                <span>
                                    <b>
                                        {$L.l5576}: “{query.trim()}”
                                    </b>
                                </span>
                                <kbd>{/Mac|iPhone|iPad/.test(navigator.platform) ? "⌘" : "Ctrl"} ↵</kbd>
                            </button>
                        )}
                    </section>
                    <footer data-palette-keys>
                        <span>
                            <kbd>↑</kbd>
                            <kbd>↓</kbd> {$L.l5577}
                        </span>
                        <span>
                            <kbd>↵</kbd> {$L.l5578}
                        </span>
                        <span>
                            <kbd>{/Mac|iPhone|iPad/.test(navigator.platform) ? "⌘" : "Ctrl"}</kbd>
                            <kbd>↵</kbd> {$L.l5579}
                        </span>
                        <span>
                            <kbd>esc</kbd> {$L.l5580}
                        </span>
                    </footer>
                </article>
            );
        },
    };
};

(QuickSearch as any)._id = props._screen.id;

/** ⌘K on a Mac, Ctrl K elsewhere (the box in the top bar shows the right one). */
export const useCtrlKQuickSearch = () =>
    $U.events.set(["keydown"], $V.events, (incident) => {
        const event = incident as KeyboardEvent;
        if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "k") {
            incident.preventDefault();
            $V.dialogs.list.has(props._screen.id) ? $U.dialog.close(props) : $U.dialog.open<any>(QuickSearch, props);
        }
    });
